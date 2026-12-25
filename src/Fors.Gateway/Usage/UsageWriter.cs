using System.Threading.Channels;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Usage;

/// <summary>Work item for the background writer: one usage record, and the alert levels its request found budgets at.</summary>
public sealed record UsageWork(UsageRecord Record, IReadOnlyList<AlertCandidate> Alerts);

/// <summary>
/// Decouples request latency from database writes: usage metadata is queued in a bounded channel and written
/// in batches. Once a batch has committed, <see cref="BudgetAlerts"/> is told which alert levels may have been reached.
/// <para>
/// When the database refuses a batch, the <see cref="IUsageJournal"/> keeps it (<see cref="UsageJournalMode.Spill"/>,
/// the default): the writer keeps draining the queue into the journal, so requests are not held up and nothing is
/// dropped, and writes the journaled batches once the database is back. Batches of an instance that stopped are taken
/// over by another one. With <see cref="UsageJournalMode.Always"/> every batch is journaled before it is written, so a
/// crash loses nothing. Without a journal (or when it is full) a failed batch is kept in memory and retried; the queue
/// then fills and callers wait (back-pressure) for a bounded time, after which the caller drops and logs the record.
/// None of this is on the request path: requests only ever add to the in-memory queue.
/// </para>
/// </summary>
public sealed partial class UsageWriter : BackgroundService
{
    private const int Capacity = 10_000;

    /// <summary>Most records written at once. COPY makes a large batch cheap; under load the queue drains in a few writes.</summary>
    private const int MaxBatch = 5_000;

    private readonly Channel<UsageWork> _channel = Channel.CreateBounded<UsageWork>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    private readonly ILogger<UsageWriter> _logger;
    private readonly UsageBatchStore _store;

    /// <summary>Null without a journal.</summary>
    private readonly UsageJournalLoop? _journal;
    private readonly bool _journalFirst;
    private readonly TimeSpan _batchWindow;
    private int _inFlight;
    private int _inFlightRecords;
    private int _pending;

    /// <summary>
    /// Without <paramref name="journal"/> (or with <see cref="UsageJournalMode.Off"/> in <paramref name="options"/>) a
    /// refused batch is retried in memory, as before the journal existed.
    /// </summary>
    public UsageWriter(IServiceScopeFactory scopes, BudgetAlerts alerts, TimeProvider time, ILogger<UsageWriter> logger, GatewayMetrics metrics,
        IUsageJournal? journal = null, Microsoft.Extensions.Options.IOptions<GatewayOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        _logger = logger;
        _batchWindow = TimeSpan.FromMilliseconds(options?.Value.UsageBatchWindowMs ?? 0);
        // The parts log under this class's category: together they are the usage writer to whoever reads the log.
        _store = new UsageBatchStore(scopes, alerts, time, logger);
        var journalOptions = options?.Value.UsageJournal ?? new UsageJournalOptions { Mode = UsageJournalMode.Off };
        _journal = journal is null || journalOptions.Mode == UsageJournalMode.Off ? null : new UsageJournalLoop(journal, journalOptions, _store, time, logger);
        _journalFirst = journalOptions.Mode == UsageJournalMode.Always;
        metrics.ObserveQueueDepth(() => _channel.Reader.Count);
    }

    public int QueueDepth => _channel.Reader.Count;

    public UsageWriterStatus Status => new(QueueDepth, Capacity, Volatile.Read(ref _inFlightRecords), _store.LastWriteAt, _store.ConsecutiveFailures, _journal?.Count ?? 0);

    /// <summary>Queues the work if there is room right now (the usual case, without waiting or allocating).</summary>
    public bool TryEnqueue(UsageWork work) => _channel.Writer.TryWrite(work);

    public ValueTask EnqueueAsync(UsageWork work, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(work, cancellationToken);

    /// <summary>
    /// Marks a request whose response has been sent but whose usage is not queued yet, so <see cref="FlushAsync"/>
    /// also waits for it. Dispose once the record is queued.
    /// </summary>
    public PendingUsage TrackPending()
    {
        Interlocked.Increment(ref _pending);
        return new PendingUsage(this);
    }

    /// <summary>
    /// Waits until everything queued so far has been written (tests, graceful shutdown). With
    /// <paramref name="includeJournal"/> false, batches in a durable journal count as safe: they need not be written yet.
    /// </summary>
    public async Task FlushAsync(CancellationToken cancellationToken, bool includeJournal = true)
    {
        while (Volatile.Read(ref _pending) > 0 || _channel.Reader.Count > 0 || Interlocked.CompareExchange(ref _inFlight, 0, 0) > 0
               || (includeJournal && _journal is { Count: > 0 }))
        {
            await Task.Delay(20, cancellationToken);
        }
    }

    public readonly struct PendingUsage(UsageWriter writer) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref writer._pending);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Drain queued usage before shutdown so billing data is not lost on deploys. Batches in a durable journal are safe
        // there (another instance, or this one after the restart, writes them), so a database outage does not hold up the stop.
        try
        {
            await FlushAsync(cancellationToken, includeJournal: _journal is not { IsDurable: true });
        }
        catch (OperationCanceledException)
        {
            LogShutdownDropped(_logger, UnwrittenRecords());
        }

        await base.StopAsync(cancellationToken);
    }

    /// <summary>What a stop loses now: the queue, the batch being written, and a journal that is only in this process's memory.</summary>
    private int UnwrittenRecords() =>
        _channel.Reader.Count + Volatile.Read(ref _inFlightRecords) + (_journal is { IsDurable: false } ? _journal.Records : 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Journaled batches are retried and abandoned ones taken over by a loop of their own, so the writer loop below is
        // the same with or without a journal while the database is healthy.
        var journalLoop = _journal?.RunAsync(stoppingToken) ?? Task.CompletedTask;
        var batch = new List<UsageWork>(MaxBatch);
        try
        {
            while (await _channel.Reader.WaitToReadAsync(stoppingToken))
            {
                Interlocked.Increment(ref _inFlight);
                try
                {
                    // Let the first records collect: a write costs several statements however small it is. Not when a
                    // full batch is waiting already (the writer is the bottleneck then, and waiting would only add to the queue).
                    if (_batchWindow > TimeSpan.Zero && _channel.Reader.Count < MaxBatch)
                    {
                        await Task.Delay(_batchWindow, stoppingToken);
                    }

                    while (batch.Count < MaxBatch && _channel.Reader.TryRead(out var item))
                    {
                        batch.Add(item);
                    }

                    Volatile.Write(ref _inFlightRecords, batch.Count);
                    await ProcessAsync(batch, stoppingToken);
                }
                finally
                {
                    batch.Clear();
                    Volatile.Write(ref _inFlightRecords, 0);
                    Interlocked.Decrement(ref _inFlight);
                }
            }
        }
        finally
        {
            await journalLoop;
        }
    }

    /// <summary>Writes a new batch, journaling it first (Always) or when the database refuses it (Spill).</summary>
    private async Task ProcessAsync(List<UsageWork> batch, CancellationToken cancellationToken)
    {
        if (_journal is null)
        {
            await _store.WriteUntilDoneAsync(batch, triedBefore: false, cancellationToken);
            return;
        }

        string? journaled = null;
        if (_journalFirst)
        {
            journaled = await _journal.TryAddAsync(batch, cancellationToken);
        }

        // While the database is known to be down, new batches go straight to the journal.
        if (_store.RefusedJustNow)
        {
            journaled ??= await _journal.TryAddAsync(batch, cancellationToken);
            if (journaled is not null)
            {
                _journal.Remember(journaled);
                return;
            }

            await _store.WriteUntilDoneAsync(batch, triedBefore: false, cancellationToken);
            return;
        }

        if (await _store.TryWriteAsync(batch, retry: false, cancellationToken))
        {
            if (journaled is not null)
            {
                await _journal.ForgetAsync(journaled, cancellationToken);
            }

            return;
        }

        journaled ??= await _journal.TryAddAsync(batch, cancellationToken);
        if (journaled is not null)
        {
            _journal.Remember(journaled);
            return;
        }

        // The journal is full or unavailable: keep the batch in memory and retry, as without one.
        await _store.WriteUntilDoneAsync(batch, triedBefore: true, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Shutdown timed out with {Count} usage records unwritten")]
    private static partial void LogShutdownDropped(ILogger logger, int count);
}

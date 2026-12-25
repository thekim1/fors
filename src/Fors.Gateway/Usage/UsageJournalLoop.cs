using System.Text.Json;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Usage;

/// <summary>
/// The usage journal's side of <see cref="UsageWriter"/>: puts batches in the <see cref="IUsageJournal"/>, and in a loop of its own writes them
/// to the database when it takes them again and takes over batches of instances that stopped.
/// </summary>
internal sealed partial class UsageJournalLoop(IUsageJournal journal, UsageJournalOptions options, UsageBatchStore store, TimeProvider time, ILogger logger)
{
    /// <summary>Journaled batches written per pass, so new records are not kept waiting behind a long backlog.</summary>
    private const int MaxBatchesPerPass = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>This instance's journaled batches not yet in the database, oldest first: added by the writer loop, written by this one.</summary>
    private readonly List<string> _journaled = [];
    private readonly Lock _lock = new();
    private int _count;
    private long _nextHousekeeping;

    /// <summary>Batches of this instance that wait in the journal.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>Whether what is journaled survives this process.</summary>
    public bool IsDurable => journal.IsDurable;

    /// <summary>Records in the batches that wait in the journal.</summary>
    public int Records
    {
        get
        {
            lock (_lock)
            {
                return _journaled.Sum(UsageJournalBatches.Records);
            }
        }
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(UsageBatchStore.RetryInterval, time);
        try
        {
            do
            {
                try
                {
                    await HousekeepingAsync(stoppingToken);
                    await WriteJournaledAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogJournalFailed(logger, ex.GetType().Name, 0);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>The journaled batch's name, or null when the journal is full or unavailable.</summary>
    public async Task<string?> TryAddAsync(List<UsageWork> batch, CancellationToken cancellationToken)
    {
        var name = UsageJournalBatches.Name(Guid.NewGuid().ToString("N"), batch.Count);
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(JournalBatch.Of(batch), Json);
            if (await journal.AddAsync(name, payload, batch.Count, options.MaxRecords, cancellationToken))
            {
                return name;
            }

            LogJournalFull(logger, batch.Count, options.MaxRecords);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogJournalFailed(logger, ex.GetType().Name, batch.Count);
        }

        return null;
    }

    /// <summary>The loop writes this batch, already in the journal, to the database.</summary>
    public void Remember(string batch)
    {
        lock (_lock)
        {
            if (!_journaled.Contains(batch))
            {
                _journaled.Add(batch);
            }

            Volatile.Write(ref _count, _journaled.Count);
        }
    }

    private void Written(string batch)
    {
        lock (_lock)
        {
            _journaled.Remove(batch);
            Volatile.Write(ref _count, _journaled.Count);
        }
    }

    /// <summary>Takes a batch the database has out of the journal.</summary>
    public async Task ForgetAsync(string batch, CancellationToken cancellationToken)
    {
        try
        {
            await journal.RemoveAsync(batch, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Already in the database: an instance that takes the batch over finds its records stored and skips them.
            LogJournalFailed(logger, ex.GetType().Name, UsageJournalBatches.Records(batch));
        }
    }

    /// <summary>Writes this instance's journaled batches, oldest first, while the database takes them.</summary>
    private async Task WriteJournaledAsync(CancellationToken cancellationToken)
    {
        for (var i = 0; i < MaxBatchesPerPass; i++)
        {
            if (store.RefusedJustNow)
            {
                return;
            }

            string name;
            lock (_lock)
            {
                if (_journaled.Count == 0)
                {
                    return;
                }

                name = _journaled[0];
            }

            byte[]? payload;
            try
            {
                payload = await journal.GetAsync(name, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJournalFailed(logger, ex.GetType().Name, UsageJournalBatches.Records(name));
                return;
            }

            if (payload is not null)
            {
                var batch = JsonSerializer.Deserialize<JournalBatch>(payload, Json)!.ToWork();
                // The batch may already be stored (a commit whose answer was lost, an instance that wrote it before it
                // stopped): written as a retry, which skips request ids already there.
                if (!await store.TryWriteAsync(batch, retry: true, cancellationToken))
                {
                    return;
                }

                LogJournalWritten(logger, batch.Count);
                await ForgetAsync(name, cancellationToken);
            }

            Written(name);
        }
    }

    /// <summary>
    /// Now and then: tells other instances this one still works on its journaled batches, and takes over batches of
    /// instances that stopped (after <see cref="UsageJournalOptions.AbandonedAfterSeconds"/> without a sign of life).
    /// </summary>
    private async Task HousekeepingAsync(CancellationToken cancellationToken)
    {
        var now = time.GetTimestamp();
        if (now < _nextHousekeeping)
        {
            return;
        }

        var abandoned = TimeSpan.FromSeconds(options.AbandonedAfterSeconds);
        var interval = TimeSpan.FromSeconds(Math.Min(30, options.AbandonedAfterSeconds / 4.0));
        _nextHousekeeping = now + (long)(interval.TotalSeconds * time.TimestampFrequency);
        try
        {
            string[] mine;
            lock (_lock)
            {
                mine = [.. _journaled];
            }

            await journal.TouchAsync(mine, cancellationToken);
            foreach (var batch in await journal.ClaimAbandonedAsync(abandoned, 100, cancellationToken))
            {
                if (!mine.Contains(batch))
                {
                    LogJournalTakenOver(logger, UsageJournalBatches.Records(batch));
                    Remember(batch);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogJournalFailed(logger, ex.GetType().Name, 0);
        }
    }

    /// <summary>
    /// A batch as journaled: the records, and the alert levels without the budget entity. <c>SpentUsd</c> is the counter; an instance of an
    /// earlier release that takes the batch over stores an alert from these fields.
    /// </summary>
    private sealed record JournalBatch(List<UsageRecord> Records, List<JournalAlert> Alerts)
    {
        public static JournalBatch Of(List<UsageWork> batch) => new(
            [.. batch.Select(w => w.Record)],
            [.. batch.SelectMany((w, i) => w.Alerts.Select(a => new JournalAlert(i, a.Budget.Id, a.Budget.Scope, a.Budget.ScopeId, a.Budget.LimitUsd,
                a.Window.Start, a.Window.End, a.ThresholdPercent, a.Counter, a.Budget.Unit, a.Budget.LimitTokens)))]);

        public List<UsageWork> ToWork() => [.. Records.Select((r, i) => new UsageWork(r, [.. Alerts.Where(a => a.Record == i).Select(a =>
            new AlertCandidate(new Budget { Id = a.BudgetId, Scope = a.Scope, ScopeId = a.ScopeId, LimitUsd = a.LimitUsd, Unit = a.Unit, LimitTokens = a.LimitTokens },
                new Domain.Budgets.PeriodWindow(a.Start, a.End), a.ThresholdPercent, a.SpentUsd))]))];
    }

    private sealed record JournalAlert(int Record, Guid BudgetId, BudgetScope Scope, Guid ScopeId, decimal LimitUsd, DateTimeOffset Start,
        DateTimeOffset End, int ThresholdPercent, decimal SpentUsd, BudgetUnit Unit = BudgetUnit.Usd, long LimitTokens = 0);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Usage journal is full ({MaxRecords} records); keeping {Count} usage records in memory")]
    private static partial void LogJournalFull(ILogger logger, int count, long maxRecords);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Usage journal unavailable ({ExceptionType}) for {Count} usage records")]
    private static partial void LogJournalFailed(ILogger logger, string exceptionType, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Count} journaled usage records")]
    private static partial void LogJournalWritten(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Took over a journaled batch of {Count} usage records from a stopped gateway instance")]
    private static partial void LogJournalTakenOver(ILogger logger, int count);
}

using Microsoft.EntityFrameworkCore;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Persistence;

namespace Fors.Gateway.Usage;

/// <summary>
/// Writes batches of usage to Postgres, one transaction each: the records and when their keys were last used. Then tells <see cref="BudgetAlerts"/>
/// which alert levels their budgets may have reached. Knows whether the database took the last batch. The writer loop and the journal loop of
/// <see cref="UsageWriter"/> both use it.
/// </summary>
internal sealed partial class UsageBatchStore(IServiceScopeFactory scopes, BudgetAlerts alerts, TimeProvider time, ILogger logger)
{
    /// <summary>How long after a refused write the database is tried again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    private readonly LastUsedTracker _lastUsed = new();
    private int _consecutiveFailures;
    private long _lastWriteTicks;
    private long _retryAt;

    public int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

    public DateTimeOffset? LastWriteAt => Interlocked.Read(ref _lastWriteTicks) is > 0 and var ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>The database refused a batch less than <see cref="RetryInterval"/> ago.</summary>
    public bool RefusedJustNow => time.GetTimestamp() < Interlocked.Read(ref _retryAt);

    /// <summary>
    /// Retries the batch until it is written (no journal, or the journal is full). A batch that was <paramref name="triedBefore"/> may be stored
    /// already, by a commit whose answer was lost.
    /// </summary>
    public async Task WriteUntilDoneAsync(List<UsageWork> batch, bool triedBefore, CancellationToken cancellationToken)
    {
        for (var retry = triedBefore; !await TryWriteAsync(batch, retry, cancellationToken); retry = true)
        {
            await Task.Delay(RetryInterval, time, cancellationToken);
        }
    }

    /// <summary>
    /// Whether the batch is stored now. With <paramref name="retry"/>, records an earlier attempt may have stored are looked up first and skipped.
    /// </summary>
    public async Task<bool> TryWriteAsync(List<UsageWork> batch, bool retry, CancellationToken cancellationToken)
    {
        try
        {
            await WriteBatchAsync(batch, retry, cancellationToken);
            Interlocked.Exchange(ref _lastWriteTicks, time.GetUtcNow().UtcTicks);
            Volatile.Write(ref _consecutiveFailures, 0);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Interlocked.Increment(ref _consecutiveFailures);
            Interlocked.Exchange(ref _retryAt, time.GetTimestamp() + (long)(RetryInterval.TotalSeconds * time.TimestampFrequency));
            LogWriteFailed(logger, ex.GetType().Name, batch.Count);
            return false;
        }
    }

    private async Task WriteBatchAsync(List<UsageWork> batch, bool retry, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        var lastUsed = _lastUsed.Due(batch.Select(b => b.Record));
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        // The retrying execution strategy only allows a transaction it can re-run as a whole.
        var attempts = retry ? 1 : 0;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            HashSet<string> persisted = new(StringComparer.Ordinal);
            if (attempts++ > 0)
            {
                // The batch is written in one transaction, so only a commit whose answer was lost leaves it written already.
                // Request ids are set before the write (unlike row ids), so they find such rows.
                var requestIds = batch.Select(b => b.Record.RequestId).ToArray();
                persisted.UnionWith(await db.UsageRecords.AsNoTracking().Where(r => requestIds.Contains(r.RequestId)).Select(r => r.RequestId)
                    .ToListAsync(ct));
            }

            await db.CopyUsageRecordsAsync(batch.Select(b => b.Record).Where(r => !persisted.Contains(r.RequestId)), ct);
            await db.UpdateKeysLastUsedAsync(lastUsed, ct);
            await transaction.CommitAsync(ct);
        }, cancellationToken);

        _lastUsed.Written(lastUsed, time.GetUtcNow());

        // Only now can the records be added up and compared with the levels.
        foreach (var alert in batch.SelectMany(b => b.Alerts))
        {
            alerts.Report(alert);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to write {Count} usage records ({ExceptionType}); retaining batch for retry")]
    private static partial void LogWriteFailed(ILogger logger, string exceptionType, int count);
}

using Microsoft.EntityFrameworkCore;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Persistence;

namespace Fors.Gateway.Usage;

/// <summary>
/// Writes batches of usage to Postgres, one transaction each: the records, the budget alerts they raised and when their keys were last used.
/// Knows whether the database took the last batch. The writer loop and the journal loop of <see cref="UsageWriter"/> both use it.
/// </summary>
internal sealed partial class UsageBatchStore(IServiceScopeFactory scopes, AlertNotifier alerts, TimeProvider time, ILogger logger)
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
        var newAlerts = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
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
            var raised = await AddNewAlertsAsync(db, batch, ct);
            await db.UpdateKeysLastUsedAsync(lastUsed, ct);
            await transaction.CommitAsync(ct);
            return raised;
        }, cancellationToken);

        _lastUsed.Written(lastUsed, time.GetUtcNow());

        // Committed: notify now. A retry of a batch whose commit answer was lost finds these alerts stored and does not raise them again.
        foreach (var alert in newAlerts)
        {
            LogBudgetAlert(logger, alert.Scope.ToString(), alert.ScopeId, alert.ThresholdPercent);
            alerts.Enqueue(alert);
        }
    }

    /// <summary>Stores the batch's alerts not raised before: unique per (budget, period, threshold), one query for the whole batch.</summary>
    private async Task<List<AlertEvent>> AddNewAlertsAsync(GatewayDbContext db, List<UsageWork> batch, CancellationToken cancellationToken)
    {
        var newAlerts = new List<AlertEvent>();
        var groups = batch.SelectMany(b => b.Alerts).GroupBy(a => (a.Budget.Id, a.Window.Start, a.ThresholdPercent)).ToList();
        if (groups.Count == 0)
        {
            return newAlerts;
        }

        var budgetIds = groups.Select(g => g.Key.Id).Distinct().ToArray();
        var starts = groups.Select(g => g.Key.Start).Distinct().ToArray();
        var raised = (await db.AlertEvents.AsNoTracking()
                .Where(a => budgetIds.Contains(a.BudgetId) && starts.Contains(a.PeriodStart))
                .Select(a => new { a.BudgetId, a.PeriodStart, a.ThresholdPercent })
                .ToListAsync(cancellationToken))
            .Select(a => (a.BudgetId, a.PeriodStart, a.ThresholdPercent))
            .ToHashSet();
        foreach (var group in groups.Where(g => !raised.Contains(g.Key)))
        {
            var (budgetId, start, threshold) = group.Key;
            var a = group.MaxBy(x => x.SpentUsd)!;
            var tokens = a.Budget.Unit == BudgetUnit.Tokens;
            newAlerts.Add(new AlertEvent
            {
                BudgetId = budgetId,
                Scope = a.Budget.Scope,
                ScopeId = a.Budget.ScopeId,
                PeriodStart = start,
                ThresholdPercent = threshold,
                SpentUsd = tokens ? 0 : decimal.Round(a.SpentUsd, 2),
                LimitUsd = tokens ? 0 : a.Budget.LimitUsd,
                SpentTokens = tokens ? (long)a.SpentUsd : null,
                LimitTokens = tokens ? a.Budget.LimitTokens : null,
                Timestamp = time.GetUtcNow(),
            });
        }

        db.AlertEvents.AddRange(newAlerts);
        await db.SaveChangesAsync(cancellationToken);
        return newAlerts;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to write {Count} usage records ({ExceptionType}); retaining batch for retry")]
    private static partial void LogWriteFailed(ILogger logger, string exceptionType, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Budget alert: {Scope} {ScopeId} reached {Threshold} %")]
    private static partial void LogBudgetAlert(ILogger logger, string scope, Guid scopeId, int threshold);
}

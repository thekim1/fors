using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.Gateway.Budgets;

/// <summary>
/// Raises budget alerts. A budget's shared counter holds what has been spent and what running requests have reserved, so a
/// request that finds it at an alert level knows only that the level may have been reached (<see cref="AlertCandidate"/>).
/// Once the request's usage is stored, this loop adds up the budget's usage records, and stores and sends the alert of every
/// level they have reached. While the counter is at a level they have not reached, it looks again. So no alert comes early,
/// and none is lost because requests ran at the same time. None of this is on the request path.
/// </summary>
public sealed partial class BudgetAlerts(BudgetService budgets, IServiceScopeFactory scopes, AlertNotifier notifier, TimeProvider time, ILogger<BudgetAlerts> logger)
    : BackgroundService
{
    /// <summary>The least time between two looks at a budget. By the second one, other instances have stored their usage too.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a budget is looked at after the last report. Its counter can stay at a level that is not reached: an instance
    /// that stopped with requests running leaves their reservations behind.
    /// </summary>
    public static readonly TimeSpan WatchTime = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A budget with so many records that adding them up takes long is looked at a twentieth of the time at most.</summary>
    private const int RestPerLook = 20;

    /// <summary>What requests have reported since the last look.</summary>
    private readonly ConcurrentDictionary<(Guid BudgetId, DateTimeOffset PeriodStart), PeriodWindow> _reported = new();

    /// <summary>The budgets to look at. Only the loop uses it.</summary>
    private readonly Dictionary<(Guid BudgetId, DateTimeOffset PeriodStart), Watched> _watched = [];

    private sealed class Watched(PeriodWindow window)
    {
        public PeriodWindow Window => window;
        public long ReportedAt { get; set; }
        public long LookedAt { get; set; }
        public TimeSpan Rest { get; set; }

        /// <summary>Whether to look without a new report: the counter is at a level that was not reached.</summary>
        public bool LookAgain { get; set; }
    }

    /// <summary>A request whose usage is stored found the budget's counter at an alert level. Never waits.</summary>
    public void Report(AlertCandidate alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        _reported[(alert.Budget.Id, alert.Window.Start)] = alert.Window;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(await LookAsync(all: false, stoppingToken) ? Tick : Interval, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        // The usage writer has stopped by now: what its last batches reported is still looked at. What there is no time for,
        // the budget's next request reports.
        using var timeout = new CancellationTokenSource(StopTimeout, time);
        try
        {
            await LookAsync(all: true, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
        }
    }

    /// <summary>Looks at the budgets that are due, or at <paramref name="all"/> of them. False when the database or the shared store did not answer.</summary>
    internal async Task<bool> LookAsync(bool all, CancellationToken cancellationToken)
    {
        foreach (var (key, window) in _reported)
        {
            _reported.TryRemove(key, out _);
            if (!_watched.TryGetValue(key, out var watched))
            {
                _watched.Add(key, watched = new Watched(window));
            }

            (watched.ReportedAt, watched.LookAgain) = (time.GetTimestamp(), true);
        }

        // The one looked at longest ago first, so that a budget that cannot be added up does not keep the others waiting.
        var due = _watched.Where(w => all || time.GetElapsedTime(w.Value.LookedAt) >= w.Value.Rest).OrderBy(w => w.Value.LookedAt).ToList();
        foreach (var (key, watched) in due)
        {
            if (!watched.LookAgain)
            {
                _watched.Remove(key);
                continue;
            }

            var started = time.GetTimestamp();
            try
            {
                // Given up only after a look that worked: a full budget has no requests that would report it once more.
                watched.LookAgain = await LookAsync(key.BudgetId, watched.Window, cancellationToken) && time.GetElapsedTime(watched.ReportedAt) <= WatchTime;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogFailed(logger, ex.GetType().Name, key.BudgetId);
                watched.LookedAt = time.GetTimestamp();
                return false;
            }

            var rest = time.GetElapsedTime(started) * RestPerLook;
            (watched.LookedAt, watched.Rest) = (time.GetTimestamp(), rest > Interval ? rest : Interval);
        }

        return true;
    }

    /// <summary>Raises the alerts of the levels the budget has reached. Whether its counter is at another level, which may be reached soon.</summary>
    private async Task<bool> LookAsync(Guid budgetId, PeriodWindow window, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        // As it is now: its limit, levels or period may have changed since the request, or it may be gone.
        var budget = await db.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Id == budgetId && b.IsActive, cancellationToken);
        if (budget is null || BudgetPeriods.GetWindow(budget.Period, window.Start) != window)
        {
            return false;
        }

        var stored = await db.AlertEvents.AsNoTracking().Where(a => a.BudgetId == budgetId && a.PeriodStart == window.Start)
            .Select(a => a.ThresholdPercent).ToListAsync(cancellationToken);
        var open = budget.AlertThresholds.Except(stored).Order().ToList();
        if (open.Count > 0)
        {
            var counter = await budgets.CounterAsync(budget, window, cancellationToken);
            var spent = await db.SpentAsync(budget, window, cancellationToken);
            foreach (var threshold in open.FindAll(t => BudgetEvaluator.HasReached(budget, t, spent)))
            {
                var alert = Alert(budget, window, threshold, spent);
                if (await db.AddAlertAsync(alert, cancellationToken))
                {
                    LogBudgetAlert(logger, alert.Scope.ToString(), alert.ScopeId, threshold);
                    notifier.Enqueue(alert);
                }

                open.Remove(threshold);
                stored.Add(threshold);
            }

            // A counter that is gone (Redis was emptied) says nothing.
            open.RemoveAll(t => counter is { } c && !BudgetEvaluator.HasReached(budget, t, c));
        }

        budgets.AlertsStored(budgetId, window.Start, stored);
        return open.Count > 0;
    }

    private AlertEvent Alert(Budget budget, PeriodWindow window, int threshold, decimal spent)
    {
        var tokens = budget.Unit == BudgetUnit.Tokens;
        return new AlertEvent
        {
            BudgetId = budget.Id,
            Scope = budget.Scope,
            ScopeId = budget.ScopeId,
            PeriodStart = window.Start,
            ThresholdPercent = threshold,
            SpentUsd = tokens ? 0 : decimal.Round(spent, 2),
            LimitUsd = tokens ? 0 : budget.LimitUsd,
            SpentTokens = tokens ? (long)spent : null,
            LimitTokens = tokens ? budget.LimitTokens : null,
            Timestamp = time.GetUtcNow(),
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Budget alert: {Scope} {ScopeId} reached {Threshold} %")]
    private static partial void LogBudgetAlert(ILogger logger, string scope, Guid scopeId, int threshold);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not look at the alert levels of budget {BudgetId} ({ExceptionType}); trying again")]
    private static partial void LogFailed(ILogger logger, string exceptionType, Guid budgetId);
}

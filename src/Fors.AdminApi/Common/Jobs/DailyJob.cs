using Microsoft.EntityFrameworkCore;

namespace Fors.AdminApi.Common.Jobs;

/// <summary>
/// A <see cref="ScheduledJob"/> that runs soon after the admin API starts and then every 24 hours, and remembers this instance's last run.
/// Switched off, it does not run on request either.
/// </summary>
/// <typeparam name="TResult">The figures of a run; the default value is a run that did nothing.</typeparam>
public abstract class DailyJob<TResult>(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, TimeSpan firstRunDelay)
    : ScheduledJob(scopes, time, logger)
    where TResult : struct
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public abstract bool Enabled { get; }

    /// <summary>Null when the job is switched off.</summary>
    public DateTimeOffset? NextRunAt { get; private set; }

    /// <summary>When this instance's last run ended; null before the first.</summary>
    public DateTimeOffset? LastRunAt { get; private set; }

    public TResult LastResult { get; private set; }

    /// <summary>Another admin API instance did the last run, and has its figures.</summary>
    public bool LastRunElsewhere { get; private set; }

    /// <summary>Why the last run failed, as shown in the admin UI.</summary>
    public string? LastError { get; private set; }

    public override bool TryTrigger() => Enabled && base.TryTrigger();

    protected override DateTimeOffset? Schedule(DateTimeOffset now) =>
        NextRunAt = Enabled ? now + (NextRunAt is null ? firstRunDelay : Interval) : null;

    protected override void OnFailed(Exception exception) => Finish(default, Describe(exception));

    protected void Finish(TResult result, string? error = null)
    {
        LastRunAt = Now;
        LastResult = result;
        LastError = error;
        LastRunElsewhere = false;
    }

    protected void FinishElsewhere()
    {
        Finish(default);
        LastRunElsewhere = true;
    }

    /// <summary>
    /// Does <paramref name="work"/> in one transaction, or nothing (null) while another admin API instance does it. The work saves its own changes;
    /// if an administrator saved one of the same rows meanwhile, it is done again with what is stored now.
    /// </summary>
    /// <param name="lockKey">The key of the transaction-scoped advisory lock: any constant of the job's own, the same in every instance.</param>
    protected static async Task<TResult?> InOneInstanceAsync(AdminContext ctx, long lockKey, Func<Task<TResult>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await OnceInOneInstanceAsync(ctx, lockKey, work, ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
            }
        }
    }

    private static async Task<TResult?> OnceInOneInstanceAsync(AdminContext ctx, long lockKey, Func<Task<TResult>> work, CancellationToken ct) =>
        await ctx.Db.Database.CreateExecutionStrategy().ExecuteAsync<TResult?>(async () =>
        {
            ctx.Db.ChangeTracker.Clear();
            await using var transaction = await ctx.Db.Database.BeginTransactionAsync(ct);
            if (!await ctx.Db.Database.SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock({lockKey}) AS "Value" """).SingleAsync(ct))
            {
                return null;
            }

            var result = await work();
            await transaction.CommitAsync(ct);
            return result;
        });
}

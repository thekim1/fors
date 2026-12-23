using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Common.Jobs;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Settings;

/// <summary>
/// Removes usage, refused-credential, alert and audit rows older than the retention set in the admin UI, every night and on
/// demand, through the database function <c>fors_retention_step</c> (it saves monthly totals before usage is removed). Several
/// admin API instances may run it at the same time: the function serialises them on the settings row.
/// </summary>
public sealed partial class RetentionService(IServiceScopeFactory scopes, IOptions<RetentionOptions> options, TimeProvider time, ILogger<RetentionService> logger)
    : ScheduledJob(scopes, time, logger)
{
    public bool Enabled => options.Value.Enabled;

    /// <summary>The next scheduled run after <paramref name="now"/>, or null when the nightly run is off.</summary>
    public DateTimeOffset? NextRunAt(DateTimeOffset now)
    {
        if (!Enabled)
        {
            return null;
        }

        var runAt = TimeOnly.ParseExact(options.Value.RunAt, "HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var local = TimeZoneInfo.ConvertTime(now, BudgetPeriods.Stockholm);
        for (var day = 0; day <= 2; day++)
        {
            var candidate = DateOnly.FromDateTime(local.DateTime).AddDays(day).ToDateTime(runAt);
            var at = new DateTimeOffset(candidate, BudgetPeriods.Stockholm.GetUtcOffset(candidate));
            if (at > now)
            {
                return at.ToUniversalTime();
            }
        }

        return now.AddDays(1);
    }

    protected override DateTimeOffset? Schedule(DateTimeOffset now) => NextRunAt(now);

    /// <summary>One complete run. Its outcome is saved for every instance to show, also when it failed.</summary>
    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<GatewayDbContext>();
        var batch = options.Value.BatchSize;
        long removed = 0;
        string? error = null;
        try
        {
            long step;
            do
            {
                step = await db.Database.SqlQuery<long>($"""SELECT fors_retention_step({batch}) AS "Value" """).SingleAsync(ct);
                removed += step;
            }
            while (step > 0);
            LogRun(logger, removed);
        }
        catch (Exception ex) when (!IsShutdown(ex, ct))
        {
            error = Describe(ex);
            LogRunFailed(logger, ex, removed);
        }

        await db.Settings.Where(s => s.Id == GatewaySettings.SingletonId).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.RetentionLastRunAt, Now)
            .SetProperty(s => s.RetentionLastRunDeleted, removed)
            .SetProperty(s => s.RetentionLastRunError, error), ct);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Data retention run removed {Removed} rows")]
    private static partial void LogRun(ILogger logger, long removed);

    [LoggerMessage(Level = LogLevel.Error, Message = "Data retention run failed after removing {Removed} rows; the next run continues")]
    private static partial void LogRunFailed(ILogger logger, Exception ex, long removed);
}

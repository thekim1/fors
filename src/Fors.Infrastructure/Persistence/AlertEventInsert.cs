using Microsoft.EntityFrameworkCore;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence;

/// <summary>How the gateway stores a budget alert: once per budget, period and level, whichever instance is first.</summary>
public static class AlertEventInsert
{
    /// <summary>Stores <paramref name="alert"/> unless its budget has one for the level in the period already. Whether it was stored.</summary>
    public static async Task<bool> AddAlertAsync(this GatewayDbContext db, AlertEvent alert, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(alert);
        var added = await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "AlertEvents" ("Id", "BudgetId", "Scope", "ScopeId", "PeriodStart", "ThresholdPercent", "SpentUsd", "LimitUsd",
                 "SpentTokens", "LimitTokens", "Timestamp", "Acknowledged")
             VALUES ({alert.Id}, {alert.BudgetId}, {alert.Scope.ToString()}, {alert.ScopeId}, {alert.PeriodStart.ToUniversalTime()}, {alert.ThresholdPercent},
                 {alert.SpentUsd}, {alert.LimitUsd}, {alert.SpentTokens}, {alert.LimitTokens}, {alert.Timestamp.ToUniversalTime()}, {alert.Acknowledged})
             ON CONFLICT ("BudgetId", "PeriodStart", "ThresholdPercent") DO NOTHING
             """, cancellationToken);
        // None: another instance was first, or it was stored just now but the answer was lost and the statement ran again.
        return added == 1 || await db.AlertEvents.AnyAsync(a => a.Id == alert.Id, cancellationToken);
    }
}

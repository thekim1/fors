using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Budgets;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Common;
using Fors.AdminApi.RoutingRules;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Attention;

/// <summary>
/// The Overview's <i>Needs attention</i>: everything that fails, will fail or waits for a decision, from where each is kept.
/// Nothing is stored, so an item is gone once its cause is. Keys and budgets are those the user manages; the rest is the
/// gateway admins' and left out for others.
/// </summary>
public sealed class AttentionService(
    AdminContext ctx, BudgetAdminService budgets, RoutingRuleService rules, ModelAvailabilityService availability, ICircuitBreakerStore circuits)
{
    /// <summary>As the mark in the key list (<c>EXPIRING_SOON_DAYS</c> in the admin UI).</summary>
    public const int KeyDays = 14;

    /// <summary>As the mark in the model list (<c>RETIRING_SOON_DAYS</c> in the admin UI).</summary>
    public const int RetirementDays = 60;

    /// <summary>From this many days before a model retires it is a warning, not a notice.</summary>
    public const int RetirementWarningDays = 30;

    /// <summary>How long a rejected credential or an empty account is shown when nothing has used the provider since.</summary>
    public const int AccountDays = 1;

    public async Task<AttentionItem[]> ListAsync(CancellationToken ct)
    {
        List<AttentionItem> items = [.. await AlertsAsync(ct), .. await KeysAsync(ct), .. await DepartmentEmailsAsync(ct)];
        if (ctx.IsAdmin)
        {
            items.AddRange(await CatalogAsync(ct));
        }

        return [.. items.OrderByDescending(i => i.Severity).ThenBy(i => i.Kind)
            .ThenBy(i => i.ExpiresAt).ThenBy(i => i.RetiresOn).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id)];
    }

    private async Task<IEnumerable<AttentionItem>> AlertsAsync(CancellationToken ct)
    {
        var alerts = await budgets.AlertsAsync(acknowledged: false, ct);
        var ids = alerts.Where(a => a.ThresholdPercent >= 100).Select(a => a.BudgetId).Distinct().ToList();
        var periods = await ctx.Db.Budgets.AsNoTracking().Where(b => ids.Contains(b.Id) && b.IsActive).ToDictionaryAsync(b => b.Id, b => b.Period, ct);
        return alerts.Select(a =>
        {
            // A budget that is used up refuses requests until its period ends; an alert from an earlier period only waits to be read.
            var refuses = a.ThresholdPercent >= 100 && periods.TryGetValue(a.BudgetId, out var period) && BudgetPeriods.GetWindow(period, ctx.Now).Start == a.PeriodStart;
            return new AttentionItem(AttentionKind.BudgetAlert, refuses ? AttentionSeverity.Critical : AttentionSeverity.Warning, a.Id, a.ScopeName, Alert: a);
        });
    }

    private async Task<IEnumerable<AttentionItem>> KeysAsync(CancellationToken ct)
    {
        var until = ctx.Now.AddDays(KeyDays);
        var keys = await ctx.ManagedKeys().AsNoTracking().Where(VirtualKey.HasStatus(KeyStatus.Active, ctx.Now)).Where(k => k.ExpiresAt <= until)
            .Select(k => new { k.Id, k.Name, Team = k.Team!.Name, k.ExpiresAt, k.IntegrationRole }).ToListAsync(ct);
        return keys.Select(k => new AttentionItem(AttentionKind.KeyExpiring, AttentionSeverity.Warning, k.Id, k.Name, k.Team, ExpiresAt: k.ExpiresAt,
            CredentialKey: k.IntegrationRole == IntegrationRole.Credential));
    }

    /// <summary>Departments whose own recipients were refused; a mail server that fails for everyone is the gateway admins'.</summary>
    private async Task<IEnumerable<AttentionItem>> DepartmentEmailsAsync(CancellationToken ct) =>
        (await ctx.Db.DepartmentEmails.AsNoTracking().Where(e => e.Enabled && e.LastFailure != null && ctx.Db.EmailSettings.Any(s => s.Enabled))
            .Join(ctx.Departments(), e => e.DepartmentId, d => d.Id, (e, d) => new { d.Id, d.Name, e.LastFailure }).ToListAsync(ct))
        .Select(e => new AttentionItem(AttentionKind.EmailFailing, AttentionSeverity.Warning, e.Id, e.Name, Message: e.LastFailure.ToString()));

    private async Task<List<AttentionItem>> CatalogAsync(CancellationToken ct)
    {
        var state = await CatalogState.LoadAsync(ctx.Db, ct);
        var unlisted = (await availability.UnlistedAsync(null, ct)).Where(m => m.Severity != UnlistedSeverity.Notice).ToList();
        // These routes and rules are on their provider's item, where they are fixed.
        var explained = unlisted.SelectMany(m => m.Routes.Concat(m.RoutingRules)).Where(Fails).Select(u => u.Id).ToHashSet();

        List<AttentionItem> items = [.. await CircuitsAsync(ct), .. unlisted.GroupBy(m => (m.ProviderId, m.ProviderName)).Select(Unlisted)];
        items.AddRange(state.Routes.Where(r => r.IsEnabled && !state.Works(r) && !explained.Contains(r.Id))
            .Select(r => new AttentionItem(AttentionKind.RouteFails, AttentionSeverity.Critical, r.Id, r.Name)));
        items.AddRange((await rules.ListAsync(null, null, null, ct)).Select(Rule).OfType<AttentionItem>()
            .Where(i => i.Kind != AttentionKind.RuleFails || !explained.Contains(i.Id)));
        items.AddRange(Retiring(state));
        items.AddRange((await ctx.Db.EmailSettings.AsNoTracking().Where(s => s.Enabled && s.LastFailure != null).Select(s => s.LastFailure).ToListAsync(ct))
            .Select(f => new AttentionItem(AttentionKind.EmailFailing, AttentionSeverity.Warning, Guid.Empty, "Email notifications", Message: f.ToString())));
        items.AddRange(await UnpricedAsync(state, ct));
        return items;
    }

    private static bool Fails(UnlistedModelUse use) => use.IsEnabled && !use.HasWorkingTarget;

    private async Task<IEnumerable<AttentionItem>> CircuitsAsync(CancellationToken ct)
    {
        var providers = await ctx.Db.ProviderAccounts.AsNoTracking().Where(p => p.IsEnabled)
            .Select(p => new { p.Id, p.Name, p.IsDrained, p.CredentialChangedAt }).ToListAsync(ct);
        var open = await circuits.GetOpenAsync(providers.Select(p => p.Id).ToArray(), ct);
        var unusable = await UnusableAccountsAsync(ct);
        List<AttentionItem> items = [];
        foreach (var p in providers)
        {
            // The pause ends after a few minutes without anything being fixed, so what failed last counts too.
            AttentionKind? kind = open.TryGetValue(p.Id, out var reason)
                ? reason switch
                {
                    CircuitReason.CredentialRejected => AttentionKind.CredentialRejected,
                    CircuitReason.OutOfCredit => AttentionKind.OutOfCredit,
                    _ => AttentionKind.CircuitOpen,
                }
                : !p.IsDrained && unusable.TryGetValue(p.Id, out var last) && !(p.CredentialChangedAt > last.At) && !await AnsweredSinceAsync(p.Id, last.At, ct)
                    ? last.Cause == ProviderFailureCause.OutOfCredit ? AttentionKind.OutOfCredit : AttentionKind.CredentialRejected
                    : null;
            if (kind is { } found)
            {
                items.Add(new AttentionItem(found, AttentionSeverity.Critical, p.Id, p.Name));
            }
        }

        return items;
    }

    /// <summary>Per provider, the last time in <see cref="AccountDays"/> that it rejected the credential or was out of credit.</summary>
    private async Task<Dictionary<Guid, (DateTimeOffset At, ProviderFailureCause Cause)>> UnusableAccountsAsync(CancellationToken ct)
    {
        var since = ctx.Now.AddDays(-AccountDays);
        var rows = await ctx.Db.FailedAttempts.AsNoTracking()
            .Where(f => f.LastSeen >= since && (f.Cause == ProviderFailureCause.CredentialRejected || f.Cause == ProviderFailureCause.OutOfCredit))
            .GroupBy(f => new { f.ProviderAccountId, f.Cause })
            .Select(g => new { g.Key.ProviderAccountId, g.Key.Cause, At = g.Max(f => f.LastSeen) }).ToListAsync(ct);
        return rows.GroupBy(r => r.ProviderAccountId).ToDictionary(g => g.Key, g =>
        {
            var last = g.MaxBy(r => r.At)!;
            return (last.At, last.Cause);
        });
    }

    /// <summary>Asked only about a provider whose last such failure is recent, so it reads the few usage records after it.</summary>
    private Task<bool> AnsweredSinceAsync(Guid provider, DateTimeOffset at, CancellationToken ct) =>
        ctx.Db.UsageRecords.AsNoTracking().AnyAsync(u => u.Timestamp > at && u.ProviderAccountId == provider && u.Outcome == RequestOutcome.Success, ct);

    private static AttentionItem Unlisted(IGrouping<(Guid Id, string Name), UnlistedModelDto> provider) => new(
        AttentionKind.ModelsUnlisted, provider.Any(m => m.Severity == UnlistedSeverity.Critical) ? AttentionSeverity.Critical : AttentionSeverity.Warning,
        provider.Key.Id, provider.Key.Name, Models: [.. provider.Select(m => m.PublicName)],
        Failing: [.. provider.SelectMany(m => m.Routes.Concat(m.RoutingRules)).Where(Fails).Select(u => u.Name).Distinct()]);

    /// <summary>The rule's most important problem; null when it has none.</summary>
    private static AttentionItem? Rule(RuleView r)
    {
        AttentionItem Item(AttentionKind kind, AttentionSeverity severity, string? message = null, IReadOnlyList<string>? models = null) =>
            new(kind, severity, r.Id, r.Name, Message: message, Models: models);

        if (r.IsOrphaned)
        {
            return Item(AttentionKind.RuleNeedsOwner, r.IsEnabled ? AttentionSeverity.Warning : AttentionSeverity.Notice);
        }

        if (!r.IsEnabled)
        {
            return null;
        }

        if (r.ValidationErrors.Count > 0)
        {
            return Item(AttentionKind.RuleIgnored, AttentionSeverity.Warning, r.ValidationErrors[0].Message);
        }

        // A chained rule's target may be a name that only another rule handles: it is neither missing nor unavailable.
        var dead = r.MissingModels.Concat(r.UnavailableModels.Select(m => m.Model)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return r.Targets.Select(t => t.Model).Concat(r.Fallbacks).All(dead.Contains) ? Item(AttentionKind.RuleFails, AttentionSeverity.Critical)
            : r.MissingModels.Count > 0 ? Item(AttentionKind.RuleMissesModel, AttentionSeverity.Warning, models: r.MissingModels)
            : null;
    }

    private IEnumerable<AttentionItem> Retiring(CatalogState state)
    {
        var today = DateOnly.FromDateTime(ctx.Now.UtcDateTime);
        return state.Models
            .Where(m => m.IsEnabled && m.ProviderAccount is { IsEnabled: true } && !m.IsUnlisted && m.RetiresOn <= today.AddDays(RetirementDays))
            .Select(m => new AttentionItem(AttentionKind.ModelRetiring,
                m.RetiresOn <= today.AddDays(RetirementWarningDays) ? AttentionSeverity.Warning : AttentionSeverity.Notice,
                m.Id, m.Name, m.ProviderAccount!.Name, RetiresOn: m.RetiresOn));
    }

    private async Task<IEnumerable<AttentionItem>> UnpricedAsync(CatalogState state, CancellationToken ct)
    {
        var now = ctx.Now;
        var ids = (await ctx.Db.ModelDeployments.AsNoTracking()
            .Where(m => m.IsEnabled && m.ProviderAccount!.IsEnabled && !m.Prices.Any(p => p.EffectiveFrom <= now)).Select(m => m.Id).ToListAsync(ct)).ToHashSet();
        return state.Models.Where(m => ids.Contains(m.Id)).GroupBy(m => (m.ProviderAccountId, m.ProviderAccount!.Name))
            .Select(p => new AttentionItem(AttentionKind.ModelsUnpriced, AttentionSeverity.Notice, p.Key.ProviderAccountId, p.Key.Name,
                Models: [.. p.Select(m => m.Name).Order(StringComparer.OrdinalIgnoreCase)]));
    }
}

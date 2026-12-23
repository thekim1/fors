using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Common;
using Fors.Domain;

namespace Fors.AdminApi.Auditing;

/// <summary>What an audit entry is about, as recorded: the type, the id and the details.</summary>
public readonly record struct AuditSubject(string EntityType, string? EntityId, string? Details);

/// <summary>
/// The names of what audit entries are about. The name recorded with the entry comes first, since it was right then and is
/// there after a delete; entries without one (a price, a circuit) get today's name. A budget or alert has its owner's.
/// One query per kind, however many entries are asked for.
/// </summary>
public sealed class AuditNames(AdminContext ctx, OwnerScopeResolver owners)
{
    /// <summary>One name per subject, in the same order; null where there is none (settings, exports, something deleted).</summary>
    public async Task<IReadOnlyList<string?>> OfAsync(IReadOnlyList<AuditSubject> subjects, CancellationToken ct)
    {
        var recorded = subjects.Select(s => Recorded(s.Details)).ToList();
        var missing = subjects.Where((_, i) => recorded[i].Name is null).ToList();
        var current = await CurrentAsync(missing, ct);
        var ownerOf = await OwnersAsync(subjects, recorded, ct);
        var ownerNames = await owners.AllNamesAsync(ownerOf.OfType<Owner>(), ct);
        return [.. subjects.Select((s, i) => recorded[i].Name
            ?? (ownerOf[i] is { } owner ? ownerNames.GetValueOrDefault(owner) : null)
            ?? (Guid.TryParse(s.EntityId, out var id) ? current.GetValueOrDefault((s.EntityType, id)) : null))];
    }

    private async Task<Dictionary<(string Type, Guid Id), string>> CurrentAsync(List<AuditSubject> subjects, CancellationToken ct)
    {
        var names = new Dictionary<(string, Guid), string>();
        foreach (var group in subjects.GroupBy(s => s.EntityType))
        {
            var ids = Ids(group);
            if (ids.Length > 0 && Named(group.Key, ids) is { } query)
            {
                foreach (var row in await query.ToListAsync(ct)) { names[(group.Key, row.Id)] = row.Name; }
            }
        }

        return names;
    }

    private IQueryable<NamedRow>? Named(string entityType, Guid[] ids) => entityType switch
    {
        AuditEntities.Department => ctx.Db.Departments.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.Team => ctx.Db.Teams.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.VirtualKey => ctx.Db.VirtualKeys.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.Integration => ctx.Db.Integrations.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.DataApiKey => ctx.Db.DataApiKeys.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.Provider => ctx.Db.ProviderAccounts.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.Model => ctx.Db.ModelDeployments.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.Route => ctx.Db.RouteAliases.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        AuditEntities.RoutingRule => ctx.Db.RoutingRules.Where(x => ids.Contains(x.Id)).Select(x => new NamedRow(x.Id, x.Name)),
        _ => null,
    };

    /// <summary>The owners of budgets and alerts: as recorded, else as the budget or alert has it now.</summary>
    private async Task<Owner?[]> OwnersAsync(IReadOnlyList<AuditSubject> subjects, List<RecordedName> recorded, CancellationToken ct)
    {
        var alertIds = Ids(subjects.Where(s => s.EntityType == AuditEntities.Alert));
        var alerts = alertIds.Length == 0 ? [] : await ctx.Db.AlertEvents.Where(a => alertIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => Owner.Of(a.Scope, a.ScopeId), ct);
        return [.. subjects.Select((s, i) => s.EntityType switch
        {
            AuditEntities.Budget => recorded[i].Owner,
            AuditEntities.Alert when Guid.TryParse(s.EntityId, out var id) && alerts.TryGetValue(id, out var owner) => owner,
            _ => (Owner?)null,
        })];
    }

    private static Guid[] Ids(IEnumerable<AuditSubject> subjects) =>
        [.. subjects.Select(s => Guid.TryParse(s.EntityId, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct()];

    /// <summary>The name, or a budget's owner, in the snapshot after the change, else before it. Details that are not such a snapshot have none.</summary>
    private static RecordedName Recorded(string? details)
    {
        if (details is null || !details.StartsWith('{')) { return default; }
        try
        {
            using var document = JsonDocument.Parse(details);
            RecordedName found = default;
            foreach (var side in (ReadOnlySpan<string>)["after", "before"])
            {
                if (!document.RootElement.TryGetProperty(side, out var snapshot) || snapshot.ValueKind != JsonValueKind.Object) { continue; }
                found = new RecordedName(found.Name ?? Text(snapshot, "name"), found.Owner ?? OwnerIn(snapshot));
            }

            return found;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static Owner? OwnerIn(JsonElement snapshot) =>
        Enum.TryParse<BudgetScope>(Text(snapshot, "scope"), out var scope) && Enum.IsDefined(scope) && Guid.TryParse(Text(snapshot, "scopeId"), out var id)
            ? Owner.Of(scope, id) : null;

    private static string? Text(JsonElement snapshot, string property) =>
        snapshot.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private readonly record struct RecordedName(string? Name, Owner? Owner);

    private sealed record NamedRow(Guid Id, string Name);
}

using Microsoft.EntityFrameworkCore;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>What unlisted models affect, and how serious that is (docs/model-availability.md, <i>What an unlisted model affects</i>).</summary>
internal static class Impact
{
    public static async Task<UnlistedModelDto[]> UnlistedAsync(GatewayDbContext db, DateTimeOffset now, Guid? providerId, CancellationToken ct)
    {
        var state = await CatalogState.LoadAsync(db, ct);
        var unlisted = state.Models.Where(m => m.UpstreamMissingSince is not null && (providerId is null || m.ProviderAccountId == providerId)).ToList();
        if (unlisted.Count == 0)
        {
            return [];
        }

        var ids = unlisted.Select(m => (Guid?)m.Id).ToList();
        var since = now - ImpactService.RequestWindow;
        var requests = await db.UsageRecords.AsNoTracking()
            .Where(u => ids.Contains(u.ModelDeploymentId) && u.Timestamp >= since)
            .GroupBy(u => u.ModelDeploymentId)
            .Select(g => new { Id = g.Key!.Value, Count = g.LongCount() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var allowLists = await db.VirtualKeys.AsNoTracking()
            .Where(k => k.RevokedAt == null && k.AllowedModels.Count > 0)
            .Select(k => k.AllowedModels).ToListAsync(ct);

        var result = new List<UnlistedModelDto>(unlisted.Count);
        foreach (var m in unlisted)
        {
            var names = state.Names.Of(m);
            var allowing = state.Names.Allowing(m);
            var usedByRoutes = state.Routes.Where(r => r.Targets.Any(t => t.ModelDeploymentId == m.Id))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new UnlistedModelUse(r.Id, r.Name, r.IsEnabled, state.Works(r))).ToArray();
            var usedByRules = state.Rules.Where(r => CatalogState.Uses(r, names))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new UnlistedModelUse(r.Id, r.Name, r.IsEnabled, state.Works(r))).ToArray();
            var keys = allowLists.Count(list => list.Any(allowing.Contains));
            var count = requests.GetValueOrDefault(m.Id);

            var uses = usedByRoutes.Concat(usedByRules).Where(u => u.IsEnabled).ToList();
            var severity =
                m.UpstreamMissingAcknowledged ? UnlistedSeverity.Notice
                : uses.Any(u => !u.HasWorkingTarget) ? UnlistedSeverity.Critical
                : m.IsEnabled && (uses.Count > 0 || keys > 0 || count > 0) ? UnlistedSeverity.Warning
                : UnlistedSeverity.Notice;

            result.Add(new UnlistedModelDto(
                m.Id, m.Name, state.Names.Public(m), m.ProviderAccountId, m.ProviderAccount!.Name, m.UpstreamModel, m.Kind, m.IsEnabled,
                m.UpstreamMissingSince!.Value, m.UpstreamMissingAcknowledged, severity, usedByRoutes, usedByRules, keys, count));
        }

        return [.. result.OrderByDescending(r => r.Severity).ThenBy(r => r.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.PublicName, StringComparer.OrdinalIgnoreCase)];
    }
}

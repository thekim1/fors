using Microsoft.EntityFrameworkCore;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>What unlisted models affect, and how serious that is (docs/model-availability.md, <i>What an unlisted model affects</i>).</summary>
internal static class Impact
{
    private static readonly TimeSpan RequestWindow = TimeSpan.FromDays(7);

    /// <summary>A model the gateway can send a request to and expect an answer from.</summary>
    public static bool Working(ModelDeployment m) => m.IsEnabled && !m.IsUnlisted && m.ProviderAccount is { IsAvailable: true };

    /// <summary>The names routing rules may use for the model: its name, its public name and <c>provider/name</c>.</summary>
    public static HashSet<string> NamesOf(ModelDeployment m, IReadOnlyDictionary<Guid, string> publicNames) =>
        new(StringComparer.OrdinalIgnoreCase) { m.Name, publicNames[m.Id], PublicModelNames.Qualified(m.ProviderAccount!.Name, m.Name) };

    public static async Task<UnlistedModelDto[]> UnlistedAsync(GatewayDbContext db, DateTimeOffset now, Guid? providerId, CancellationToken ct)
    {
        var all = await db.ModelDeployments.AsNoTracking().Include(m => m.ProviderAccount).ToListAsync(ct);
        var unlisted = all.Where(m => m.UpstreamMissingSince is not null && (providerId is null || m.ProviderAccountId == providerId)).ToList();
        if (unlisted.Count == 0)
        {
            return [];
        }

        var publicNames = PublicModelNames.Public(all);
        var byId = all.ToDictionary(m => m.Id);
        var routes = await db.RouteAliases.AsNoTracking().Include(r => r.Targets).ToListAsync(ct);
        var routesByName = routes.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        var modelsByName = new Dictionary<string, ModelDeployment>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in all)
        {
            modelsByName.TryAdd(publicNames[m.Id], m);
            modelsByName.TryAdd(PublicModelNames.Qualified(m.ProviderAccount!.Name, m.Name), m);
        }
        var rules = await db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct);

        bool RouteWorks(RouteAlias r) => r.IsEnabled && r.Targets.Any(t => byId.TryGetValue(t.ModelDeploymentId, out var m) && Working(m));

        // A name as the gateway resolves it: a route first, then a model.
        bool NameWorks(string name) =>
            routesByName.TryGetValue(name, out var route) ? RouteWorks(route)
            : modelsByName.TryGetValue(name, out var model) && Working(model);

        bool RuleWorks(RoutingRule r) => r.IsEnabled && (r.Targets.Any(t => NameWorks(t.Model)) || r.Fallbacks.Any(NameWorks));

        var ids = unlisted.Select(m => (Guid?)m.Id).ToList();
        var since = now - RequestWindow;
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
            var names = NamesOf(m, publicNames);
            var usedByRoutes = routes.Where(r => r.Targets.Any(t => t.ModelDeploymentId == m.Id))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new UnlistedModelUse(r.Id, r.Name, r.IsEnabled, RouteWorks(r))).ToArray();
            var usedByRules = rules.Where(r => r.Targets.Any(t => names.Contains(t.Model)) || r.Fallbacks.Any(names.Contains))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new UnlistedModelUse(r.Id, r.Name, r.IsEnabled, RuleWorks(r))).ToArray();
            var keys = allowLists.Count(list => list.Any(names.Contains));
            var count = requests.GetValueOrDefault(m.Id);

            var uses = usedByRoutes.Concat(usedByRules).Where(u => u.IsEnabled).ToList();
            var severity =
                m.UpstreamMissingAcknowledged ? UnlistedSeverity.Notice
                : uses.Any(u => !u.HasWorkingTarget) ? UnlistedSeverity.Critical
                : m.IsEnabled && (uses.Count > 0 || keys > 0 || count > 0) ? UnlistedSeverity.Warning
                : UnlistedSeverity.Notice;

            result.Add(new UnlistedModelDto(
                m.Id, m.Name, publicNames[m.Id], m.ProviderAccountId, m.ProviderAccount!.Name, m.UpstreamModel, m.Kind, m.IsEnabled,
                m.UpstreamMissingSince!.Value, m.UpstreamMissingAcknowledged, severity, usedByRoutes, usedByRules, keys, count));
        }

        return [.. result.OrderByDescending(r => r.Severity).ThenBy(r => r.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.PublicName, StringComparer.OrdinalIgnoreCase)];
    }
}

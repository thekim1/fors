using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Catalog;

/// <summary>Why a request to a route target, or to a name a routing rule uses, does not get an answer.</summary>
public enum TargetProblem
{
    ModelDisabled,
    ProviderDisabled,
    ProviderDrained,

    /// <summary>The provider no longer lists the model, and no admin has said to keep it (docs/model-availability.md).</summary>
    NotListed,
    RouteDisabled,

    /// <summary>The route is on, but none of its targets works.</summary>
    RouteWithoutTarget,
}

/// <summary>
/// The models, routes and routing rules as saved, and which of them work: the one answer to "does a request get anywhere?" for
/// the unlisted models, the impact of a change, and the lists of routes and rules. Every question can be asked as if some
/// models were gone (<c>without</c>).
/// </summary>
internal sealed class CatalogState(IReadOnlyList<ModelDeployment> models, IReadOnlyList<RouteAlias> routes, IReadOnlyList<RoutingRule> rules)
{
    private readonly Dictionary<Guid, ModelDeployment> _models = models.ToDictionary(m => m.Id);
    private readonly Dictionary<string, RouteAlias> _routes = routes.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ModelDeployment> Models { get; } = models;
    public IReadOnlyList<RouteAlias> Routes { get; } = routes;
    public IReadOnlyList<RoutingRule> Rules { get; } = rules;
    public ModelNames Names { get; } = new(models, routes.Select(r => r.Name));

    public static async Task<CatalogState> LoadAsync(GatewayDbContext db, CancellationToken ct) => new(
        await db.ModelDeployments.AsNoTracking().Include(m => m.ProviderAccount).ToListAsync(ct),
        await db.RouteAliases.AsNoTracking().Include(r => r.Targets).ToListAsync(ct),
        await db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct));

    /// <summary>The route of that name; null when there is none.</summary>
    public RouteAlias? Route(string name) => _routes.GetValueOrDefault(name);

    /// <summary>Why the model does not answer; null when the gateway can send it a request and expect an answer.</summary>
    public static TargetProblem? Problem(ModelDeployment m) =>
        !m.IsEnabled ? TargetProblem.ModelDisabled
        : m.ProviderAccount is not { IsEnabled: true } ? TargetProblem.ProviderDisabled
        : m.ProviderAccount.IsDrained ? TargetProblem.ProviderDrained
        : m.IsUnlisted ? TargetProblem.NotListed
        : null;

    public static bool Working(ModelDeployment m) => Problem(m) is null;

    public bool Works(RouteAlias r, ImmutableHashSet<Guid>? without = null) =>
        r.IsEnabled && r.Targets.Any(t => _models.TryGetValue(t.ModelDeploymentId, out var m) && Works(m, without));

    /// <summary>A rule works when it is on and one of its targets or fallbacks does.</summary>
    public bool Works(RoutingRule r, ImmutableHashSet<Guid>? without = null) =>
        r.IsEnabled && (r.Targets.Any(t => NameWorks(t.Model, without)) || r.Fallbacks.Any(f => NameWorks(f, without)));

    /// <summary>Why requests for the name get no answer; null when they do, and for a name that is no route or model.</summary>
    public TargetProblem? Problem(string name) =>
        !_routes.TryGetValue(name, out var route) ? Names.Resolve(name) is { } model ? Problem(model) : null
        : !route.IsEnabled ? TargetProblem.RouteDisabled
        : !Works(route) ? TargetProblem.RouteWithoutTarget
        : null;

    /// <summary>A name as the gateway resolves it: a route first, then a model.</summary>
    public bool NameWorks(string name, ImmutableHashSet<Guid>? without = null) =>
        _routes.TryGetValue(name, out var route) ? Works(route, without) : Names.Resolve(name) is { } model && Works(model, without);

    /// <summary>Does the rule name one of these models as target or fallback (not through a route)?</summary>
    public static bool Uses(RoutingRule r, IReadOnlySet<string> names) => r.Targets.Any(t => names.Contains(t.Model)) || r.Fallbacks.Any(names.Contains);

    private static bool Works(ModelDeployment m, ImmutableHashSet<Guid>? without) => Working(m) && without?.Contains(m.Id) != true;
}

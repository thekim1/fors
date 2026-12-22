using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// A route or routing rule that uses the models. <c>Works</c>: it has a working target now; <c>Stops</c>: it has none
/// without the models; <c>Direct</c>: it names one of them itself, so the model cannot be deleted before it is changed (a
/// rule that is not direct reaches the model through a route).
/// </summary>
/// <param name="Works">It has a working target now.</param>
/// <param name="Stops">It has none without the model.</param>
/// <param name="Direct">It names the model itself, so the model cannot be deleted before it is changed; false: a rule that reaches it through a route.</param>
public sealed record ImpactUse(Guid Id, string Name, bool IsEnabled, bool Works, bool Stops, bool Direct);

/// <summary>A key limited to models or providers that allows one of the models. <c>OnlyThese</c>: it allows nothing else that exists.</summary>
/// <param name="OnlyThese">The key allows nothing else that exists.</param>
public sealed record ImpactKey(Guid Id, string Name, string Team, bool OnlyThese);

/// <summary>
/// What uses a model, or all models of a provider: the routes, the routing rules, the keys that name them (at most
/// <see cref="ImpactService.MaxKeys"/>, those left without a model first; <c>KeyCount</c> counts all) and the requests of
/// the last 7 days.
/// </summary>
/// <param name="Keys">At most 50, those left without a model first; keyCount counts all.</param>
public sealed record ImpactDto(ImpactUse[] Routes, ImpactUse[] RoutingRules, ImpactKey[] Keys, int KeyCount, long Requests7d);

/// <summary>What a change to a model or provider would affect, asked before it is made (docs/providers-and-models.md, <i>Before a change</i>).</summary>
public sealed class ImpactService(AdminContext ctx)
{
    public const int MaxKeys = 50;
    internal static readonly TimeSpan RequestWindow = TimeSpan.FromDays(7);

    public async Task<ImpactDto> OfModelAsync(Guid id, CancellationToken ct)
    {
        var state = await CatalogState.LoadAsync(ctx.Db, ct);
        return await OfAsync(state, [state.Models.FirstOrDefault(m => m.Id == id) ?? throw NotFound.Model()], null, ct);
    }

    public async Task<ImpactDto> OfProviderAsync(Guid id, CancellationToken ct)
    {
        var provider = await ctx.Db.ProviderAccounts.AsNoTracking().Where(p => p.Id == id).Select(p => p.Name).SingleOrDefaultAsync(ct) ?? throw NotFound.Provider();
        var state = await CatalogState.LoadAsync(ctx.Db, ct);
        return await OfAsync(state, [.. state.Models.Where(m => m.ProviderAccountId == id)], provider, ct);
    }

    private async Task<ImpactDto> OfAsync(CatalogState state, List<ModelDeployment> models, string? provider, CancellationToken ct)
    {
        var ids = models.Select(m => m.Id).ToImmutableHashSet();
        var names = models.SelectMany(state.Names.Of).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var routes = state.Routes.Where(r => r.Targets.Any(t => ids.Contains(t.ModelDeploymentId)))
            .Select(r => Use(r.Id, r.Name, r.IsEnabled, state.Works(r), state.Works(r, ids), direct: true));
        var rules = state.Rules
            .Select(r => Use(r.Id, r.Name, r.IsEnabled, state.Works(r), state.Works(r, ids), CatalogState.Uses(r, names)))
            .Where(u => u.Direct || u.Stops);

        var keys = await KeysAsync(state, models, ids, provider, ct);
        var since = ctx.Now - RequestWindow;
        var wanted = ids.Select(i => (Guid?)i).ToList();
        var requests = await ctx.Db.UsageRecords.AsNoTracking().LongCountAsync(u => wanted.Contains(u.ModelDeploymentId) && u.Timestamp >= since, ct);
        return new ImpactDto(Sorted(routes), Sorted(rules), [.. keys.Take(MaxKeys)], keys.Count, requests);
    }

    private async Task<List<ImpactKey>> KeysAsync(CatalogState state, List<ModelDeployment> models, ImmutableHashSet<Guid> ids, string? provider, CancellationToken ct)
    {
        var allowing = models.SelectMany(state.Names.Allowing).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // What each name lets a key use besides these models; a route's name counts while the route exists.
        var others = state.Models.Where(m => !ids.Contains(m.Id)).SelectMany(state.Names.Allowing)
            .Concat(state.Routes.Select(r => r.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool IsProvider(string name) => string.Equals(name, provider, StringComparison.OrdinalIgnoreCase);

        var keys = await ctx.Keys().AsNoTracking()
            .Where(k => k.RevokedAt == null && (k.AllowedModels.Count > 0 || k.AllowedProviders.Count > 0))
            .Select(k => new { k.Id, k.Name, Team = k.Team!.Name, k.AllowedModels, k.AllowedProviders }).ToListAsync(ct);
        return [.. keys
            .Where(k => k.AllowedModels.Any(allowing.Contains) || k.AllowedProviders.Any(IsProvider))
            .Select(k => new ImpactKey(k.Id, k.Name, k.Team, OnlyThese:
                (k.AllowedModels.Count > 0 && !k.AllowedModels.Any(others.Contains)) || (k.AllowedProviders.Count > 0 && k.AllowedProviders.All(IsProvider))))
            .OrderByDescending(k => k.OnlyThese).ThenBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ThenBy(k => k.Id)];
    }

    private static ImpactUse Use(Guid id, string name, bool enabled, bool works, bool worksWithout, bool direct) =>
        new(id, name, enabled, works, works && !worksWithout, direct);

    private static ImpactUse[] Sorted(IEnumerable<ImpactUse> uses) =>
        [.. uses.OrderByDescending(u => u.Stops).ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)];
}

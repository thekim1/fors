using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// Which model a name leads to, resolved as the gateway does (<c>CatalogSnapshot.Resolve</c>): a route takes its name before
/// any model, then a model's public name, then <c>provider/name</c>. A plain name several providers share leads to no model.
/// Anything in the admin API that asks what a name leads to, or what a model is called, asks here, so the answer is the same for
/// rules, routes, delete, rename, replace, impact, import and export.
/// </summary>
internal sealed class ModelNames
{
    private readonly HashSet<string> _routes;
    private readonly Dictionary<Guid, string> _public;
    private readonly Dictionary<string, ModelDeployment> _byPublic = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModelDeployment> _byQualified = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each model's <see cref="ModelDeployment.ProviderAccount"/> must be loaded. Without <paramref name="routes"/> a name is only
    /// looked up among the models, as a route's own targets are.
    /// </summary>
    public ModelNames(IEnumerable<ModelDeployment> models, IEnumerable<string>? routes = null)
    {
        var all = models.OrderBy(m => m.Id).ToList();
        _routes = new HashSet<string>(routes ?? [], StringComparer.OrdinalIgnoreCase);
        _public = PublicModelNames.Public(all);
        foreach (var m in all)
        {
            _byPublic.TryAdd(_public[m.Id], m);
            _byQualified.TryAdd(Qualified(m), m);
        }
    }

    /// <summary>The names as saved; a change that is only staged is not seen.</summary>
    public static async Task<ModelNames> LoadAsync(GatewayDbContext db, CancellationToken ct) => new(
        await db.ModelDeployments.AsNoTracking().Include(m => m.ProviderAccount).ToListAsync(ct),
        await db.RouteAliases.AsNoTracking().Select(r => r.Name).ToListAsync(ct));

    /// <summary>The public name of one saved model, without loading the others.</summary>
    public static async Task<string> PublicAsync(GatewayDbContext db, ModelDeployment m, CancellationToken ct)
    {
        var pattern = LikePattern.Literal(m.Name);
        return await db.ModelDeployments.AnyAsync(x => x.Id != m.Id && EF.Functions.ILike(x.Name, pattern, LikePattern.Escape), ct) ? Qualified(m) : m.Name;
    }

    public static string Qualified(ModelDeployment m) => PublicModelNames.Qualified(m.ProviderAccount!.Name, m.Name);

    public bool IsRoute(string name) => _routes.Contains(name);

    /// <summary>Whether a request for the name gets anywhere: it is a route, or it leads to a model.</summary>
    public bool IsKnown(string name) => IsRoute(name) || Resolve(name) is not null;

    /// <summary>The model's public name: its own, or <c>provider/name</c> when another provider has a model of the same name.</summary>
    public string Public(ModelDeployment m) => _public[m.Id];

    /// <summary>The model the name leads to; null for a route's name, a shared plain name and an unknown name.</summary>
    public ModelDeployment? Resolve(string name) =>
        _routes.Contains(name) ? null : _byPublic.GetValueOrDefault(name) ?? _byQualified.GetValueOrDefault(name);

    /// <summary>Every name that leads to the model.</summary>
    public HashSet<string> Of(ModelDeployment m)
    {
        var names = Allowing(m);
        names.RemoveWhere(n => Resolve(n)?.Id != m.Id);
        return names;
    }

    /// <summary>
    /// The names a key may list to be allowed the model: its name, its public name and <c>provider/name</c>. Unlike
    /// <see cref="Of"/> this includes a shared plain name, as the gateway's <c>ResolvedModel.IsAllowedFor</c> does.
    /// </summary>
    public HashSet<string> Allowing(ModelDeployment m) => new(StringComparer.OrdinalIgnoreCase) { m.Name, Public(m), Qualified(m) };

    /// <summary>The name to write where the model is meant: its public name, or <c>provider/name</c> when a route has that name. Null when routes have both.</summary>
    public string? NameFor(ModelDeployment m) => new[] { Public(m), Qualified(m) }.FirstOrDefault(n => Resolve(n)?.Id == m.Id);
}

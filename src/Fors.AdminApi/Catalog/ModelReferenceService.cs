using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Domain.Routing;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// Routing rules and keys name models and providers in text. When such a name changes meaning, this moves the text along, so
/// that a rule sends requests to, and a key allows, what they did before. Everything here is staged with its own audit entry
/// and saved with the change that caused it.
/// </summary>
public sealed class ModelReferenceService(AdminContext ctx)
{
    /// <summary>The problem code of a 409 that asks for <see cref="ModelRequest.ConfirmSharedName"/>.</summary>
    public const string SharedNameCode = "model_name_shared";

    /// <summary>The caches a change of names touches: keys are cached apart from the rest.</summary>
    public static readonly IReadOnlyList<InvalidationKind> Affected = [InvalidationKind.Config, InvalidationKind.Keys];

    /// <summary>
    /// Renames targets and fallbacks in every rule that uses one of <paramref name="moved"/>. Targets that become the same are
    /// joined, with their weights added. Returns the names of the changed rules.
    /// </summary>
    internal async Task<List<string>> MoveRulesAsync(IReadOnlySet<string> moved, Func<string, string> rename, CancellationToken ct)
    {
        var changed = new List<string>();
        foreach (var rule in await ctx.Db.RoutingRules.Include(r => r.Targets).ToListAsync(ct))
        {
            if (!rule.Targets.Any(t => moved.Contains(t.Model)) && !rule.Fallbacks.Any(moved.Contains))
            {
                continue;
            }

            var before = RoutingRuleAudit.Of(rule);
            foreach (var target in rule.Targets)
            {
                target.Model = rename(target.Model);
            }

            foreach (var same in rule.Targets.GroupBy(t => t.Model, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                var kept = same.First();
                kept.Weight = (int)Math.Min(same.Sum(t => (long)t.Weight), RoutingRuleSet.MaxWeight);
                foreach (var extra in same.Skip(1))
                {
                    rule.Targets.Remove(extra);
                    ctx.Db.RoutingRuleTargets.Remove(extra);
                }
            }

            // A fallback list names each model once.
            rule.Fallbacks = [.. rule.Fallbacks.Select(rename).Distinct(StringComparer.OrdinalIgnoreCase)];
            rule.UpdatedAt = ctx.Now;
            ctx.StageAudit(AuditActions.Update, AuditEntities.RoutingRule, rule.Id, before, RoutingRuleAudit.Of(rule));
            changed.Add(rule.Name);
        }

        return [.. changed.Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// A provider is about to get another name: rules and keys that name <c>provider/model</c>, and keys limited to the
    /// provider, follow. Call it before the new name is saved. 409 when a new <c>provider/model</c> already means something else.
    /// </summary>
    internal async Task RenameProviderAsync(ProviderAccount provider, string newName, CancellationToken ct)
    {
        var names = await ModelNames.LoadAsync(ctx.Db, ct);
        var renamed = provider.Deployments.ToDictionary(
            m => PublicModelNames.Qualified(provider.Name, m.Name), m => PublicModelNames.Qualified(newName, m.Name), StringComparer.OrdinalIgnoreCase);
        if (renamed.Values.FirstOrDefault(n => names.IsRoute(n) || names.Resolve(n) is not null) is { } taken)
        {
            throw new ApiFaultException(409, $"The provider cannot be called {newName}: {taken} is already the name of a route or a model.");
        }

        // A route may have the old provider/model name: a rule that names it means the route, and stays.
        var moved = renamed.Keys.Where(n => !names.IsRoute(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await MoveRulesAsync(moved, n => moved.Contains(n) ? renamed[n] : n, ct);

        await MoveKeysAsync(
            // A key that names such a route may use the route and the model: it keeps the one and follows the other.
            models => models.SelectMany(n => !renamed.TryGetValue(n, out var next) ? [n] : names.IsRoute(n) ? new[] { n, next } : [next]),
            providers => providers.Select(p => string.Equals(p, provider.Name, StringComparison.OrdinalIgnoreCase) ? newName : p), ct);
    }

    /// <summary>
    /// A model of <paramref name="provider"/> is about to be called <paramref name="name"/>. When other providers have a model
    /// of that name, the plain name stops leading to a model (<see cref="PublicModelNames"/>). Rules and keys that use it get
    /// the other models' <c>provider/name</c>, so they keep their meaning, and a key does not come to allow the new model.
    /// Clients cannot be changed from here, so the first time a name becomes shared the admin must confirm it: 409 with
    /// <see cref="SharedNameCode"/> otherwise. With a route of that name the plain name keeps leading to the route, and
    /// nothing is changed or asked.
    /// </summary>
    internal async Task ShareNameAsync(string name, ProviderAccount provider, Guid? self, bool confirmed, CancellationToken ct)
    {
        var names = await ModelNames.LoadAsync(ctx.Db, ct);
        var others = (await ctx.Db.ModelDeployments.AsNoTracking().Include(m => m.ProviderAccount)
                .Where(m => m.Id != self && m.ProviderAccountId != provider.Id).ToListAsync(ct))
            .Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Id).ToList();
        if (others.Count == 0 || names.IsRoute(name))
        {
            return;
        }

        var plain = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
        if (others is [var only])
        {
            var qualified = ModelNames.Qualified(only);
            if (names.IsRoute(qualified))
            {
                throw new ApiFaultException(409, $"{name} cannot be shared by two providers: {qualified}, the other model's name from then on, is the name of a route.");
            }

            if (!confirmed)
            {
                throw await SharedNameAsync(name, provider, only, ct);
            }

            await MoveRulesAsync(plain, n => plain.Contains(n) ? qualified : n, ct);
        }

        await MoveKeysAsync(models => models.SelectMany(n => plain.Contains(n) ? others.Select(ModelNames.Qualified) : [n]), providers => providers, ct);
    }

    private async Task<ApiFaultException> SharedNameAsync(string name, ProviderAccount provider, ModelDeployment other, CancellationToken ct)
    {
        var rules = (await ctx.Db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct))
            .Where(r => r.Targets.Select(t => t.Model).Concat(r.Fallbacks).Contains(name, StringComparer.OrdinalIgnoreCase))
            .Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var keys = (await ctx.Db.VirtualKeys.AsNoTracking().Where(k => k.RevokedAt == null && k.AllowedModels.Count > 0).Select(k => k.AllowedModels).ToListAsync(ct))
            .Count(models => models.Contains(name, StringComparer.OrdinalIgnoreCase));
        var qualified = ModelNames.Qualified(other);
        return new ApiFaultException(409,
            $"{other.ProviderAccount!.Name} already has a model called {name}. With two, clients must call {qualified} or {PublicModelNames.Qualified(provider.Name, name)}; " +
            $"requests for {name} are refused. Send confirmSharedName to go on, or first create a route called {name}.",
            new Dictionary<string, object?>
            {
                ["code"] = SharedNameCode,
                ["name"] = name,
                ["existing"] = qualified,
                ["added"] = PublicModelNames.Qualified(provider.Name, name),
                ["routingRules"] = rules,
                ["keys"] = keys,
            });
    }

    /// <summary>Rewrites the allow-lists of the keys that are not revoked; a key whose lists stay the same is not touched.</summary>
    private async Task MoveKeysAsync(Func<IEnumerable<string>, IEnumerable<string>> models, Func<IEnumerable<string>, IEnumerable<string>> providers, CancellationToken ct)
    {
        var keys = await ctx.Db.VirtualKeys.Where(k => k.RevokedAt == null && (k.AllowedModels.Count > 0 || k.AllowedProviders.Count > 0)).ToListAsync(ct);
        foreach (var key in keys)
        {
            List<string> nextModels = [.. models(key.AllowedModels).Distinct(StringComparer.OrdinalIgnoreCase)];
            List<string> nextProviders = [.. providers(key.AllowedProviders).Distinct(StringComparer.OrdinalIgnoreCase)];
            if (key.AllowedModels.All(nextModels.Contains) && nextModels.All(key.AllowedModels.Contains) &&
                key.AllowedProviders.All(nextProviders.Contains) && nextProviders.All(key.AllowedProviders.Contains))
            {
                continue;
            }

            var before = KeyAudit.Of(key);
            key.AllowedModels = nextModels;
            key.AllowedProviders = nextProviders;
            ctx.StageAudit(AuditActions.Update, AuditEntities.VirtualKey, key.Id, before, KeyAudit.Of(key));
        }
    }
}

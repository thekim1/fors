using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Routing;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// <c>UpdateKeys</c>: also add the new model to the keys that are limited to the old one. <c>DryRun</c>: change nothing, only
/// answer what would change.
/// </summary>
/// <param name="UpdateKeys">Also add the new model to the keys whose allowed models name the old one only.</param>
/// <param name="DryRun">Change nothing, only answer what would change.</param>
public sealed record ReplaceModelRequest(Guid ReplacementId, bool UpdateKeys = false, bool DryRun = false) : AdminRequest;

/// <summary>Why a key that can use the old model cannot use the new one.</summary>
public enum ReplaceKeyLimit
{
    /// <summary>Its allowed models name the old model and not the new one; <see cref="ReplaceModelRequest.UpdateKeys"/> adds it.</summary>
    Model,

    /// <summary>Its allowed providers leave out the new model's provider. Never changed here.</summary>
    Provider,

    /// <summary>Its data residencies leave out the new model's. Never changed here.</summary>
    Residency,
}

/// <summary>A key that can use the old model but not the new one. <c>Updated</c>: the new model is (or would be) added to it.</summary>
/// <param name="Updated">The new model is (or would be) added to it.</param>
public sealed record ReplacedKey(Guid Id, string Name, string Team, ReplaceKeyLimit Limit, bool Updated);

/// <summary>The routes and routing rules a replacement changes, and the keys that lose a model by it.</summary>
public sealed record ReplaceModelResultDto(InUseItem[] Routes, InUseItem[] RoutingRules, ReplacedKey[] Keys);

/// <summary>Puts another model in a model's place (docs/providers-and-models.md, <i>Replacing a model</i>).</summary>
public sealed class ModelReplaceService(AdminContext ctx, ModelReferenceService references)
{
    /// <summary>
    /// Moves every route target, routing rule target and fallback from the model to the replacement and disables the model,
    /// in one transaction. A dry run does the same work and saves nothing, so it lists what the replacement would.
    /// </summary>
    public async Task<ReplaceModelResultDto> ReplaceAsync(Guid id, ReplaceModelRequest input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (id == input.ReplacementId)
        {
            throw new ApiFaultException(400, "Choose another model as the replacement.");
        }

        var all = await ctx.Db.ModelDeployments.Include(m => m.ProviderAccount).ToListAsync(ct);
        var old = all.SingleOrDefault(m => m.Id == id) ?? throw NotFound.Model();
        var replacement = Replacement(all, old, input.ReplacementId);
        var routes = await ctx.Db.RouteAliases.Include(r => r.Targets).ToListAsync(ct);
        var names = new ModelNames(all, routes.Select(r => r.Name));
        var newName = names.NameFor(replacement)
            ?? throw new ApiFaultException(409, "The replacement cannot be named in a routing rule, because routes have its names. Rename the route first.");

        var changedRoutes = routes.Where(r => r.Targets.Any(t => t.ModelDeploymentId == id)).ToList();
        foreach (var route in changedRoutes) { MoveTargets(route, id, replacement.Id); }

        // The replacement may be named in more than one way in the same rule: all of them become one name.
        var (oldNames, newNames) = (names.Of(old), names.Of(replacement));
        var rules = await references.MoveRulesAsync(oldNames, n => oldNames.Contains(n) || newNames.Contains(n) ? newName : n, ct);

        var keys = await KeysAsync(old, replacement, names, changedRoutes.Select(r => r.Name), input.UpdateKeys ? newName : null, ct);
        var result = new ReplaceModelResultDto(Sorted(changedRoutes.Select(r => new InUseItem(r.Id, r.Name))), Sorted(rules), keys);
        if (input.DryRun)
        {
            ctx.Db.ChangeTracker.Clear();
            return result;
        }

        var before = ModelAudit.Of(old);
        old.IsEnabled = false;
        await ctx.SaveAsync(AuditActions.Update, AuditEntities.Model, id, before, ModelAudit.Of(old), ModelReferenceService.Affected, ct);
        return result;
    }

    private static ModelDeployment Replacement(List<ModelDeployment> all, ModelDeployment old, Guid id)
    {
        static ApiFaultException Invalid(string message) => ApiFaultException.Validation(new Dictionary<string, string[]> { ["replacementId"] = [message] });
        var replacement = all.SingleOrDefault(m => m.Id == id) ?? throw Invalid("The replacement model does not exist.");
        return replacement.Kind != old.Kind ? throw Invalid("The replacement must be a model of the same type.")
            : !CatalogState.Working(replacement) ? throw Invalid("The replacement must be enabled, offered by its provider, and its provider enabled and not drained.")
            : replacement;
    }

    /// <summary>A route that already has the new model just loses the old one.</summary>
    private void MoveTargets(RouteAlias route, Guid from, Guid to)
    {
        var before = RouteAudit.Of(route);
        foreach (var target in route.Targets.Where(t => t.ModelDeploymentId == from).ToList())
        {
            if (route.Targets.Any(t => t.ModelDeploymentId == to))
            {
                route.Targets.Remove(target);
                ctx.Db.RouteTargets.Remove(target);
            }
            else
            {
                target.ModelDeploymentId = to;
            }
        }

        ctx.StageAudit(AuditActions.Update, AuditEntities.Route, route.Id, before, RouteAudit.Of(route));
    }

    /// <summary>
    /// The keys that can use the old model, by its name or through one of its <paramref name="routes"/>, but not the new one.
    /// With <paramref name="add"/>, that name is added to those only their allowed models stop. A key's provider and
    /// residency limits are its owner's policy: they are reported, never widened.
    /// </summary>
    private async Task<ReplacedKey[]> KeysAsync(ModelDeployment old, ModelDeployment replacement, ModelNames names, IEnumerable<string> routes, string? add, CancellationToken ct)
    {
        var (oldAllowing, newAllowing) = (names.Allowing(old), names.Allowing(replacement));
        var through = routes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keys = await ctx.Db.VirtualKeys.Include(k => k.Team)
            .Where(k => k.RevokedAt == null && (k.AllowedModels.Count > 0 || k.AllowedProviders.Count > 0 || k.AllowedResidencies.Count > 0)).ToListAsync(ct);

        var result = new List<ReplacedKey>();
        foreach (var key in keys)
        {
            var named = key.AllowedModels.Any(oldAllowing.Contains);
            if (Outside(key, old) is not null || !(named || key.AllowedModels.Count == 0 || key.AllowedModels.Any(through.Contains)))
            {
                continue; // it cannot use the old model
            }

            var limit = Outside(key, replacement) ?? (named && !key.AllowedModels.Any(newAllowing.Contains) ? ReplaceKeyLimit.Model : null);
            if (limit is not { } reason)
            {
                continue;
            }

            var update = add is not null && reason == ReplaceKeyLimit.Model;
            if (update)
            {
                var before = KeyAudit.Of(key);
                key.AllowedModels = [.. key.AllowedModels, add!];
                ctx.StageAudit(AuditActions.Update, AuditEntities.VirtualKey, key.Id, before, KeyAudit.Of(key));
            }

            result.Add(new ReplacedKey(key.Id, key.Name, key.Team!.Name, reason, update));
        }

        return [.. result.OrderBy(k => k.Limit).ThenBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ThenBy(k => k.Id)];
    }

    /// <summary>The key's provider or residency limit that leaves the model out; null when neither does.</summary>
    private static ReplaceKeyLimit? Outside(VirtualKey key, ModelDeployment m) =>
        !RouteSelector.IsProviderAllowed(m.ProviderAccount!, key.AllowedProviders) ? ReplaceKeyLimit.Provider
        : key.AllowedResidencies.Count > 0 && !key.AllowedResidencies.Contains(m.EffectiveResidency(m.ProviderAccount!)) ? ReplaceKeyLimit.Residency
        : null;

    private static InUseItem[] Sorted(IEnumerable<InUseItem> items) => [.. items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
}

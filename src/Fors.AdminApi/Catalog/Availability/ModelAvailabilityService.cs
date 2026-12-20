using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>
/// Models a provider no longer lists: recording a listing, what an unlisted model affects, and what an admin does about it.
/// The behaviour is defined in docs/model-availability.md; keep the two together.
/// </summary>
public sealed class ModelAvailabilityService(AdminContext ctx)
{
    /// <summary>The actor of the nightly check's audit entries.</summary>
    public const string SystemActor = "system:model-check";

    // ---- recording a listing -----------------------------------------------------------------------------

    /// <summary>
    /// Records what a listing says about the provider's models (<i>State changes</i>): a conclusive listing flags and
    /// unflags models and sets <see cref="ProviderAccount.ModelsCheckedAt"/>; any other result only sets
    /// <see cref="ProviderAccount.ModelsCheckError"/>. Stages the changes and their audit entries; the caller saves them.
    /// Returns the models that became unlisted.
    /// </summary>
    public static int Record(GatewayDbContext db, ProviderAccount provider, ModelListing? listing, string? error, string actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(provider);
        if (listing is null || !listing.IsConclusive)
        {
            provider.ModelsCheckError = Truncate(listing?.InconclusiveReason ?? error ?? "The model list could not be read.");
            return 0;
        }

        provider.ModelsCheckedAt = now;
        provider.ModelsCheckError = null;
        var newlyUnlisted = 0;
        foreach (var m in provider.Deployments)
        {
            if (listing.Lists(m))
            {
                m.UpstreamLastSeenAt = now;
                if (m.UpstreamMissingSince is not null)
                {
                    m.UpstreamMissingSince = null;
                    m.UpstreamMissingAcknowledged = false;
                    db.AuditLog.Add(Entry(actor, now, AuditActions.Availability, m.Id, null, ModelAvailabilityAudit.Of(m)));
                }
            }
            else if (m.UpstreamMissingSince is null)
            {
                m.UpstreamMissingSince = now;
                m.UpstreamMissingAcknowledged = false;
                db.AuditLog.Add(Entry(actor, now, AuditActions.Availability, m.Id, null, ModelAvailabilityAudit.Of(m)));
                newlyUnlisted++;
            }
        }
        return newlyUnlisted;
    }

    /// <summary>As <see cref="Record"/> for an admin's <i>Discover models</i>, saved at once (the gateways do not read these fields).</summary>
    public async Task RecordAsync(ProviderAccount provider, ModelListing? listing, string? error, CancellationToken ct)
    {
        Record(ctx.Db, provider, listing, error, ctx.Actor, ctx.Now);
        await ctx.Db.SaveChangesAsync(ct);
    }

    internal static string Truncate(string text) => text.Length <= 500 ? text : text[..500];

    internal static AuditLogEntry Entry(string actor, DateTimeOffset now, string action, Guid model, object? before, object? after) => new()
    {
        Timestamp = now, Actor = actor, Action = action, EntityType = AuditEntities.Model, EntityId = model.ToString(),
        Details = JsonSerializer.Serialize(new AuditDetails(before, after), AuditJson.Options),
    };

    // ---- impact ------------------------------------------------------------------------------------------

    /// <summary>Unlisted models (acknowledged ones too), of one provider or all, most severe first.</summary>
    public Task<UnlistedModelDto[]> UnlistedAsync(Guid? providerId, CancellationToken ct) => Impact.UnlistedAsync(ctx.Db, ctx.Now, providerId, ct);

    // ---- admin actions -----------------------------------------------------------------------------------

    /// <summary>Keeps an unlisted model as it is and drops its warning, or takes that back.</summary>
    public async Task<UnlistedModelDto> AcknowledgeAsync(Guid id, bool acknowledged, CancellationToken ct)
    {
        var m = await ctx.Db.ModelDeployments.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw NotFound.Model();
        if (m.UpstreamMissingSince is null)
        {
            throw new ApiFaultException(409, "The provider lists this model.");
        }
        if (m.UpstreamMissingAcknowledged != acknowledged)
        {
            var before = ModelAvailabilityAudit.Of(m);
            m.UpstreamMissingAcknowledged = acknowledged;
            ctx.StageAudit(AuditActions.Acknowledge, AuditEntities.Model, id, before, ModelAvailabilityAudit.Of(m));
            await ctx.Db.SaveChangesAsync(ct);
        }
        return (await UnlistedAsync(m.ProviderAccountId, ct)).Single(x => x.Id == id);
    }

    /// <summary>
    /// Moves every route target, routing rule target and fallback from the model to <paramref name="replacementId"/> and
    /// disables the model, in one transaction (<i>What an admin can do</i>). Keys' allowed models are left alone.
    /// </summary>
    public async Task<ReplaceModelResultDto> ReplaceAsync(Guid id, Guid replacementId, CancellationToken ct)
    {
        if (id == replacementId)
        {
            throw new ApiFaultException(400, "Choose another model as the replacement.");
        }
        var all = await ctx.Db.ModelDeployments.Include(m => m.ProviderAccount).ToListAsync(ct);
        var old = all.SingleOrDefault(m => m.Id == id) ?? throw NotFound.Model();
        var replacement = all.SingleOrDefault(m => m.Id == replacementId)
            ?? throw ApiFaultException.Validation(new Dictionary<string, string[]> { ["replacementId"] = ["The replacement model does not exist."] });
        if (replacement.Kind != old.Kind)
        {
            throw ApiFaultException.Validation(new Dictionary<string, string[]> { ["replacementId"] = ["The replacement must be a model of the same type."] });
        }
        if (!Impact.Working(replacement))
        {
            throw ApiFaultException.Validation(new Dictionary<string, string[]> { ["replacementId"] = ["The replacement must be enabled, offered by its provider, and its provider enabled and not drained."] });
        }

        var publicNames = PublicModelNames.Public(all);
        var oldNames = Impact.NamesOf(old, publicNames);
        var newName = publicNames[replacement.Id];

        var routes = await ctx.Db.RouteAliases.Include(r => r.Targets).Where(r => r.Targets.Any(t => t.ModelDeploymentId == id)).ToListAsync(ct);
        foreach (var route in routes)
        {
            var before = RouteAudit.Of(route);
            foreach (var target in route.Targets.Where(t => t.ModelDeploymentId == id).ToList())
            {
                if (route.Targets.Any(t => t.ModelDeploymentId == replacementId))
                {
                    route.Targets.Remove(target);
                    ctx.Db.RouteTargets.Remove(target);
                }
                else
                {
                    target.ModelDeploymentId = replacementId;
                }
            }
            ctx.StageAudit(AuditActions.Update, AuditEntities.Route, route.Id, before, RouteAudit.Of(route));
        }

        var rules = await ctx.Db.RoutingRules.Include(r => r.Targets).ToListAsync(ct);
        var changedRules = new List<string>();
        foreach (var rule in rules)
        {
            var usesTarget = rule.Targets.Any(t => oldNames.Contains(t.Model));
            var usesFallback = rule.Fallbacks.Any(oldNames.Contains);
            if (!usesTarget && !usesFallback)
            {
                continue;
            }

            var before = RoutingRuleAudit.Of(rule);
            foreach (var target in rule.Targets.Where(t => oldNames.Contains(t.Model)))
            {
                target.Model = newName;
            }
            // A fallback list names each model once.
            rule.Fallbacks = [.. rule.Fallbacks.Select(f => oldNames.Contains(f) ? newName : f).Distinct(StringComparer.OrdinalIgnoreCase)];
            rule.UpdatedAt = ctx.Now;
            ctx.StageAudit(AuditActions.Update, AuditEntities.RoutingRule, rule.Id, before, RoutingRuleAudit.Of(rule));
            changedRules.Add(rule.Name);
        }

        var modelBefore = ModelAudit.Of(old);
        old.IsEnabled = false;
        await ctx.SaveAsync(AuditActions.Update, AuditEntities.Model, id, modelBefore, ModelAudit.Of(old), InvalidationKind.Config, ct);
        return new ReplaceModelResultDto([.. routes.Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase)], [.. changedRules.Order(StringComparer.OrdinalIgnoreCase)]);
    }

    // ---- automatic disabling -----------------------------------------------------------------------------

    /// <summary>
    /// The nightly check's automatic disabling (<i>Disabling unlisted models automatically</i>): for providers with
    /// <see cref="ProviderAccount.DisableUnlistedModels"/>, disables each enabled, unacknowledged unlisted model whose routes
    /// and rules all keep a working target. Stages the changes; returns how many models it disabled.
    /// </summary>
    public static async Task<int> DisableUnlistedAsync(GatewayDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var impacts = await Impact.UnlistedAsync(db, now, null, ct);
        var candidates = impacts.Where(i => i.IsEnabled && !i.Acknowledged && i.Severity != UnlistedSeverity.Critical).Select(i => i.Id).ToHashSet();
        if (candidates.Count == 0)
        {
            return 0;
        }

        var models = await db.ModelDeployments.Include(m => m.ProviderAccount)
            .Where(m => candidates.Contains(m.Id) && m.ProviderAccount!.DisableUnlistedModels).ToListAsync(ct);
        foreach (var m in models)
        {
            var before = ModelAudit.Of(m);
            m.IsEnabled = false;
            db.AuditLog.Add(Entry(SystemActor, now, AuditActions.Update, m.Id, before, ModelAudit.Of(m)));
        }
        return models.Count;
    }
}

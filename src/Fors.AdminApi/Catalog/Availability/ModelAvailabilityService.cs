using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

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
    /// Listed models also get the provider's retirement date (<i>Retirement dates</i>), GDM's from <paramref name="gdm"/>, its
    /// public catalogue. Returns the models that became unlisted.
    /// </summary>
    public static int Record(GatewayDbContext db, ProviderAccount provider, ModelListing? listing, string? error, string actor, DateTimeOffset now, GdmCatalog? gdm)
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
            if (listing.TryGetRetiresOn(m, out var retiresOn))
            {
                var before = ModelAvailabilityAudit.Of(m);
                m.UpstreamLastSeenAt = now;
                m.UpstreamMissingSince = null;
                m.UpstreamMissingAcknowledged = false;
                if (provider.Type != ProviderType.Gdm)
                {
                    m.UpstreamRetiresOn = retiresOn;
                }
                else if ((gdm?.Find(m.ModelName) ?? gdm?.Find(m.UpstreamModel)) is { } published)
                {
                    // Without a catalogue entry (it could not be read, or lacks the model) nothing is known: the date stays.
                    m.UpstreamRetiresOn = ModelListing.Day(published.RetiresAt);
                }
                var after = ModelAvailabilityAudit.Of(m);
                if (after != before)
                {
                    db.AuditLog.Add(Entry(actor, now, AuditActions.Availability, m.Id, before, after));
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
    public async Task RecordAsync(ProviderAccount provider, ModelListing? listing, string? error, GdmCatalog? gdm, CancellationToken ct)
    {
        Record(ctx.Db, provider, listing, error, ctx.Actor, ctx.Now, gdm);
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

using Microsoft.EntityFrameworkCore;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Common;

/// <summary>Raises <see cref="IVersioned.Version"/> on each save, and the 409 for a change made to an older version.</summary>
internal static class EditVersions
{
    /// <summary>The problem code of a 409 for something that was changed after the caller read it.</summary>
    public const string ChangedCode = "changed_meanwhile";

    private const string ChangedMessage = "This was changed after you opened it, so nothing was saved. Load the new values and make your change again.";

    /// <summary>
    /// Columns no form replaces: what jobs and the gateways observe, and switches of their own. A form opened before they changed can
    /// still be saved, and leaves them as they are.
    /// </summary>
    private static readonly HashSet<(Type, string)> NotInForms =
    [
        (typeof(ProviderAccount), nameof(ProviderAccount.IsDrained)),
        (typeof(ProviderAccount), nameof(ProviderAccount.ModelsCheckedAt)),
        (typeof(ProviderAccount), nameof(ProviderAccount.ModelsCheckError)),
        (typeof(ModelDeployment), nameof(ModelDeployment.UpstreamLastSeenAt)),
        (typeof(ModelDeployment), nameof(ModelDeployment.UpstreamMissingSince)),
        (typeof(ModelDeployment), nameof(ModelDeployment.UpstreamMissingAcknowledged)),
        (typeof(ModelDeployment), nameof(ModelDeployment.UpstreamRetiresOn)),
    ];

    /// <summary>Gives everything about to be saved its next version. Saving the same changes again gives the same version.</summary>
    public static void Raise(GatewayDbContext db)
    {
        // A route's targets are rows of their own: changing only them changes the route.
        var routes = db.ChangeTracker.Entries<RouteTarget>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.State == EntityState.Deleted ? e.Property(t => t.RouteAliasId).OriginalValue : e.Entity.RouteAliasId).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<IVersioned>().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.Version = 1;
            }
            else if (entry.State == EntityState.Modified && entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(IVersioned.Version) &&
                         !NotInForms.Contains((entry.Metadata.ClrType, p.Metadata.Name))) ||
                     entry.State is EntityState.Modified or EntityState.Unchanged && entry.Entity is RouteAlias route && routes.Contains(route.Id))
            {
                entry.Entity.Version = (int)entry.Property(nameof(IVersioned.Version)).OriginalValue! + 1;
            }
        }
    }

    /// <param name="version">The version it has now; null when two changes were saved at the same instant.</param>
    /// <param name="last">Who changed it last, for those who may read the audit log.</param>
    public static ApiFaultException Changed(int? version = null, AuditLogEntry? last = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = ChangedCode };
        if (version is not null) { extensions["version"] = version; }
        if (last is not null)
        {
            extensions["changedBy"] = last.ActorName ?? last.Actor;
            extensions["changedAt"] = last.Timestamp;
        }

        return new ApiFaultException(409, ChangedMessage, extensions);
    }
}

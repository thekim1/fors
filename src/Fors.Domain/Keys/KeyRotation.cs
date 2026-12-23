using Fors.Domain.Entities;

namespace Fors.Domain.Keys;

public static class KeyRotation
{
    /// <summary>How long the old key keeps working beside the new one (never longer than its own expiry); null = not at all.</summary>
    public static TimeSpan? GracePeriod(KeyRotationMode mode) => mode switch
    {
        KeyRotationMode.Grace24Hours => TimeSpan.FromHours(24),
        KeyRotationMode.Grace7Days => TimeSpan.FromDays(7),
        _ => null,
    };

    public static IReadOnlySet<Guid> Ancestors(Guid keyId, IReadOnlyDictionary<Guid, Guid> replacements) =>
        Ancestors(keyId, PreviousKeys(replacements));

    /// <summary>Reverse of the replacement map (new key → keys it replaced), for repeated <see cref="Ancestors(Guid, ILookup{Guid, Guid})"/> calls.</summary>
    public static ILookup<Guid, Guid> PreviousKeys(IReadOnlyDictionary<Guid, Guid> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        return replacements.ToLookup(pair => pair.Value, pair => pair.Key);
    }

    public static IReadOnlySet<Guid> Ancestors(Guid keyId, ILookup<Guid, Guid> previousByReplacement)
    {
        ArgumentNullException.ThrowIfNull(previousByReplacement);
        var ids = new HashSet<Guid> { keyId };
        if (!previousByReplacement.Contains(keyId))
        {
            return ids;
        }

        var pending = new Queue<Guid>();
        pending.Enqueue(keyId);
        while (pending.TryDequeue(out var current))
        {
            foreach (var previous in previousByReplacement[current])
            {
                if (ids.Add(previous)) { pending.Enqueue(previous); }
            }
        }
        return ids;
    }

    public static IReadOnlySet<Guid> Descendants(Guid keyId, IReadOnlyDictionary<Guid, Guid> replacements)
    {
        var ids = new HashSet<Guid> { keyId };
        while (replacements.TryGetValue(keyId, out var replacement) && ids.Add(replacement))
        {
            keyId = replacement;
        }
        return ids;
    }

    /// <summary>
    /// Creates the replacement key (copying all policy settings and the expiry) and retires the old key according to
    /// <paramref name="mode"/>. The caller persists both entities and shows <c>generated.PlainText</c> once.
    /// </summary>
    public static VirtualKey Rotate(VirtualKey oldKey, GeneratedKey generated, KeyRotationMode mode, DateTimeOffset now, string? actor, string? actorName = null)
    {
        ArgumentNullException.ThrowIfNull(oldKey);
        ArgumentNullException.ThrowIfNull(generated);

        if (!oldKey.IsUsable(now))
        {
            throw new InvalidOperationException("Only active keys can be rotated.");
        }

        var replacement = new VirtualKey
        {
            TeamId = oldKey.TeamId,
            Name = oldKey.Name,
            Description = oldKey.Description,
            Prefix = generated.Prefix,
            KeyHash = generated.Hash,
            CreatedAt = now,
            CreatedBy = actor,
            CreatedByName = actorName,
            ExpiresAt = oldKey.ExpiresAt,
            AllowedModels = [.. oldKey.AllowedModels],
            AllowedResidencies = [.. oldKey.AllowedResidencies],
            AllowedProviders = [.. oldKey.AllowedProviders],
            AllowedIpRanges = [.. oldKey.AllowedIpRanges],
            PiiPolicy = oldKey.PiiPolicy,
            AttachmentPolicy = oldKey.AttachmentPolicy,
            AllowProviderTools = oldKey.AllowProviderTools,
            AllowProviderStorage = oldKey.AllowProviderStorage,
            RequireMaxResidency = oldKey.RequireMaxResidency,
            RequestsPerMinute = oldKey.RequestsPerMinute,
            TokensPerMinute = oldKey.TokensPerMinute,
            MaxConcurrentRequests = oldKey.MaxConcurrentRequests,
            RequestPolicy = oldKey.RequestPolicy,
            ContentGuardPolicy = oldKey.ContentGuardPolicy,
            IntegrationId = oldKey.IntegrationId,
            IntegrationRole = oldKey.IntegrationRole,
            IntegrationScopes = [.. oldKey.IntegrationScopes],
        };

        oldKey.RotatedToKeyId = replacement.Id;
        if (GracePeriod(mode) is { } grace)
        {
            oldKey.GraceUntil = now + grace;
        }
        else
        {
            oldKey.RevokedAt = now;
        }

        return replacement;
    }

    public static void Revoke(VirtualKey key, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(key);
        key.RevokedAt ??= now;
    }
}

using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.AdminApi.DataAccess;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

public sealed record DataApiKeyRequest(
    [property: Required, StringLength(200)] string Name,
    [property: Required, MinLength(1), MaxLength(10)] List<string> Permissions,
    [property: StringLength(1000)] string? Description = null,
    DateTimeOffset? ExpiresAt = null) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            yield return new ValidationResult("Enter a name.", [nameof(Name)]);
        }
        if (Permissions?.Any(p => !DataPermissions.IsKnown(p)) == true)
        {
            yield return new ValidationResult($"Unknown permission. Allowed: {string.Join(", ", DataPermissions.All)}.", [nameof(Permissions)]);
        }
    }
}

/// <summary>Where integrations reach the Data API (null when not configured) and the permissions a key can hold.</summary>
/// <param name="DataApiUrl">The Data API's public address; null when the admin API has no DataApi:PublicUrl.</param>
public sealed record DataAccessDto(string? DataApiUrl, IReadOnlyList<string> Permissions);

/// <param name="LastUsedAt">Approximate: the Data API records use at most every five minutes.</param>
public sealed record DataApiKeyDto(
    Guid Id, string Name, string? Description, string Prefix, IReadOnlyList<string> Permissions, KeyStatus Status,
    DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ExpiresAt, DateTimeOffset? RevokedAt, DateTimeOffset? LastUsedAt, int Version = 0)
{
    public static DataApiKeyDto Of(DataApiKey k, DateTimeOffset now) => new(
        k.Id, k.Name, k.Description, k.Prefix, k.Permissions, k.GetStatus(now), k.CreatedAt, k.CreatedBy, k.ExpiresAt, k.RevokedAt, k.LastUsedAt, k.Version);
}

/// <summary>A new Data API key with its secret, which is shown this once and never stored.</summary>
/// <param name="Secret">Shown once, never retrievable again.</param>
public sealed record DataApiKeyCreatedDto(DataApiKeyDto Key, string Secret);

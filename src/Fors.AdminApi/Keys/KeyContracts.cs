using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Networking;
using Fors.Domain.Requests;

namespace Fors.AdminApi.Keys;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

/// <param name="AllowedProviders">Provider account names the key may use. Empty = all; omitted = unchanged. Only gateway admins change them on an existing key.</param>
/// <param name="AttachmentPolicy">Omitted = Allowed on create, unchanged on update.</param>
/// <param name="AllowedIpRanges">Single IPs or CIDR networks. Empty = any address; omitted = unchanged. Refused for an assigned key, whose requests come from the integration.</param>
/// <param name="AllowProviderTools">Omitted = false on create, unchanged on update.</param>
/// <param name="RequestPolicy">On top of the team's policy. Omitted = unchanged on update; {} clears it.</param>
/// <param name="ContentGuardPolicy">The on-prem content guard (docs/content-guard.md). Omitted = Off on create, unchanged on update.</param>
/// <param name="RequireMaxResidency">Requests must send x-fors-max-residency. Omitted = off on create, unchanged on update.</param>
/// <param name="IntegrationId">The integration the key belongs to (docs/integrations.md); set on create only, an update must leave it out or repeat it.</param>
/// <param name="IntegrationRole">The key's part in it: Assigned (default with an integration) or Credential (gateway admins, in the owner team). Create only.</param>
/// <param name="IntegrationScopes">What a credential key may do on the Integration API; gateway admins only. Omitted = none on create, unchanged on update.</param>
public sealed record KeyRequest(
    Guid TeamId,
    [property: Required, StringLength(200)] string Name,
    [property: Required, MaxLength(1000)] List<string> AllowedModels,
    [property: Required, MaxLength(3)] List<DataResidency> AllowedResidencies,
    [property: EnumDataType(typeof(PiiPolicy))] PiiPolicy PiiPolicy,
    [property: StringLength(1000)] string? Description = null,
    DateTimeOffset? ExpiresAt = null,
    [property: Range(1, int.MaxValue)] int? RequestsPerMinute = null,
    [property: Range(1, int.MaxValue)] int? TokensPerMinute = null,
    bool IsEnabled = true,
    [property: MaxLength(100)] List<string>? AllowedProviders = null,
    [property: EnumDataType(typeof(AttachmentPolicy))] AttachmentPolicy? AttachmentPolicy = null,
    [property: MaxLength(NetworkRanges.MaxEntries)] List<string>? AllowedIpRanges = null,
    bool? AllowProviderTools = null,
    bool? AllowProviderStorage = null,
    [property: Range(1, 100_000)] int? MaxConcurrentRequests = null,
    RequestPolicy? RequestPolicy = null,
    [property: EnumDataType(typeof(ContentGuardPolicy))] ContentGuardPolicy? ContentGuardPolicy = null,
    bool? RequireMaxResidency = null,
    Guid? IntegrationId = null,
    [property: EnumDataType(typeof(IntegrationRole))] IntegrationRole? IntegrationRole = null,
    [property: MaxLength(20)] List<string>? IntegrationScopes = null) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AllowedModels?.Any(m => string.IsNullOrWhiteSpace(m) || m.Length > 200) == true)
        {
            yield return new ValidationResult("Model names must be 1–200 characters.", [nameof(AllowedModels)]);
        }
        if (AllowedProviders?.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > 100) == true)
        {
            yield return new ValidationResult("Provider names must be 1–100 characters.", [nameof(AllowedProviders)]);
        }
        if (AllowedIpRanges is not null && NetworkRanges.Normalize(AllowedIpRanges, out _) is { } rangeError)
        {
            yield return new ValidationResult(rangeError, [nameof(AllowedIpRanges)]);
        }
        if (AllowedResidencies?.Any(r => !Enum.IsDefined(r)) == true)
        {
            yield return new ValidationResult("The data residency is invalid.", [nameof(AllowedResidencies)]);
        }
        if (IntegrationScopes?.Any(s => !Domain.Keys.IntegrationScopes.IsKnown(s)) == true)
        {
            yield return new ValidationResult($"Unknown scope. Known scopes: {string.Join(", ", Domain.Keys.IntegrationScopes.All)}.", [nameof(IntegrationScopes)]);
        }
        if (IntegrationRole is { } role && role != Domain.IntegrationRole.None && IntegrationId is null)
        {
            yield return new ValidationResult("Choose the integration.", [nameof(IntegrationId)]);
        }
        foreach (var message in RequestPolicy?.Validate() ?? [])
        {
            yield return new ValidationResult(message, [nameof(RequestPolicy)]);
        }
    }
}

/// <param name="ExpiresAt">When the new key expires. Omitted = when the old one does, unless neverExpires.</param>
public sealed record RotateRequest(
    [property: EnumDataType(typeof(KeyRotationMode))] KeyRotationMode Mode = KeyRotationMode.RevokeImmediately,
    DateTimeOffset? ExpiresAt = null,
    bool NeverExpires = false) : AdminRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NeverExpires && ExpiresAt is not null)
        {
            yield return new ValidationResult("Send expiresAt or neverExpires, not both.", [nameof(ExpiresAt)]);
        }
    }
}

public enum RevealPurpose { Reveal, Copy }

public sealed record RevealRequest([property: EnumDataType(typeof(RevealPurpose))] RevealPurpose Purpose = RevealPurpose.Reveal) : AdminRequest;

/// <param name="AllowedModels">Empty = all models allowed.</param>
/// <param name="AllowedResidencies">Empty = all residencies allowed.</param>
/// <param name="AllowedProviders">Provider account names the key may use. Empty = all providers.</param>
/// <param name="AttachmentPolicy">Which file parts (images, documents, audio, video) requests may carry.</param>
/// <param name="CanReveal">True when the full key is stored encrypted and a gateway-admin can reveal it.</param>
/// <param name="AllowedIpRanges">Client addresses (single IPs or CIDR networks) the key may be used from. Empty = any address.</param>
/// <param name="CreatedBy">The creator's id at the sign-in provider.</param>
/// <param name="CreatedByName">The creator's name or e-mail when the key was made; null when it was not known.</param>
/// <param name="AllowProviderTools">Tools the provider runs itself (web search, MCP, ...). False: only function tools.</param>
/// <param name="AllowProviderStorage">Conversations kept at the provider (store, background, conversations). False: refused, Responses get store: false.</param>
/// <param name="MaxConcurrentRequests">Requests in flight at once across all gateway instances; null = no limit.</param>
/// <param name="ContentGuardPolicy">What the on-prem content guard does with the key's requests (docs/content-guard.md).</param>
/// <param name="RequireMaxResidency">Every request must send x-fors-max-residency (400 otherwise).</param>
/// <param name="IntegrationId">The integration the key belongs to (docs/integrations.md); null for an ordinary key.</param>
/// <param name="IntegrationRole">Assigned keys are used only through the integration; credential keys are the integration's own.</param>
/// <param name="IntegrationScopes">What a credential key may do on the Integration API.</param>
public sealed record KeyDto(
    Guid Id, Guid TeamId, string? TeamName, Guid? DepartmentId, string? DepartmentName, string Name, string? Description, string Prefix,
    KeyStatus Status, bool IsEnabled, DateTimeOffset CreatedAt, string? CreatedBy, string? CreatedByName, DateTimeOffset? ExpiresAt, DateTimeOffset? RevokedAt,
    DateTimeOffset? GraceUntil, DateTimeOffset? LastUsedAt, IReadOnlyList<string> AllowedModels, IReadOnlyList<DataResidency> AllowedResidencies,
    IReadOnlyList<string> AllowedProviders, PiiPolicy PiiPolicy, AttachmentPolicy AttachmentPolicy, int? RequestsPerMinute, int? TokensPerMinute,
    Guid? RotatedToKeyId, bool CanReveal, IReadOnlyList<string> AllowedIpRanges, bool AllowProviderTools, bool AllowProviderStorage,
    int? MaxConcurrentRequests = null, RequestPolicy? RequestPolicy = null, ContentGuardPolicy ContentGuardPolicy = ContentGuardPolicy.Off,
    bool RequireMaxResidency = false, Guid? IntegrationId = null, string? IntegrationName = null, IntegrationRole IntegrationRole = IntegrationRole.None,
    IReadOnlyList<string>? IntegrationScopes = null, int Version = 0)
{
    /// <summary>
    /// The key; <c>canReveal</c> is false for a key assigned to an integration (it has no usable secret) and for keys created
    /// before secrets were stored. <c>integrationRole</c> <c>Assigned</c> keys can only be used through the integration's
    /// credential keys (docs/integrations.md).
    /// </summary>
    public static KeyDto Of(VirtualKey k, DateTimeOffset now) => new(
        k.Id, k.TeamId, k.Team?.Name, k.Team?.DepartmentId, k.Team?.Department?.Name, k.Name, k.Description, k.Prefix,
        k.GetStatus(now), k.IsEnabled, k.CreatedAt, k.CreatedBy, k.CreatedByName, k.ExpiresAt, k.RevokedAt, k.GraceUntil, k.LastUsedAt,
        k.AllowedModels, k.AllowedResidencies, k.AllowedProviders, k.PiiPolicy, k.AttachmentPolicy, k.RequestsPerMinute, k.TokensPerMinute,
        k.RotatedToKeyId, k.EncryptedSecret is not null, k.AllowedIpRanges, k.AllowProviderTools, k.AllowProviderStorage, k.MaxConcurrentRequests,
        k.RequestPolicy, k.ContentGuardPolicy, k.RequireMaxResidency, k.IntegrationId, k.Integration?.Name, k.IntegrationRole, k.IntegrationScopes, k.Version);
}

/// <summary>A new key with its secret, which is shown this once; null for a key assigned to an integration, which has none.</summary>
/// <param name="Secret">Shown once, never retrievable again; null for a key assigned to an integration, which has no secret.</param>
public sealed record KeyCreatedDto(KeyDto Key, string? Secret);

public sealed record KeyRotatedDto(KeyDto Key, string Secret, KeyDto PreviousKey);

public sealed record KeySecretDto(string Secret);

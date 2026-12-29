using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Provisioning;

namespace Fors.AdminApi.Integrations;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change.

public sealed record IntegrationRequest(
    [property: Required, StringLength(100, MinimumLength = 1)] string Name,
    Guid OwnerTeamId,
    [property: StringLength(1000)] string? Description = null,
    bool IsActive = true) : EditRequest;

/// <summary>
/// An integration with its owner team and how many keys (not revoked) it has of each kind. Every key manager can list
/// integrations, to mark a key as assigned to one; only gateway admins change them.
/// </summary>
/// <param name="OwnerTeamName">Null, like the department and who created the integration, for a user who does not see that team.</param>
/// <param name="CredentialKeys">Keys that are not revoked, of each kind.</param>
public sealed record IntegrationDto(
    Guid Id, string Name, string? Description, Guid OwnerTeamId, string? OwnerTeamName, Guid? OwnerDepartmentId, string? OwnerDepartmentName,
    bool IsActive, DateTimeOffset CreatedAt, string? CreatedBy, int CredentialKeys, int AssignedKeys, int Version = 0)
{
    public static IntegrationDto Of(Integration i, int credentialKeys, int assignedKeys) => new(
        i.Id, i.Name, i.Description, i.OwnerTeamId, i.OwnerTeam?.Name, i.OwnerTeam?.DepartmentId, i.OwnerTeam?.Department?.Name,
        i.IsActive, i.CreatedAt, i.CreatedBy, credentialKeys, assignedKeys, i.Version);
}

/// <summary>A manifest (docs/integrations.md, <i>Provisioning from a manifest</i>) to preview or import.</summary>
public sealed record IntegrationImportRequest([property: Required, StringLength(64_000, MinimumLength = 2)] string Manifest) : AdminRequest;

/// <summary>
/// What an import created or would create. <see cref="IntegrationId"/> is null in a preview that would create the
/// integration; a key's secret is set only in the answer to the import that created it. <see cref="DefaultOwner"/>: the
/// manifest names no owner and the integration is created with the default owner made from its name (a warning says which team).
/// </summary>
/// <param name="DefaultOwner">The manifest names no owner, so the new integration gets a team (and department) made from its name; a warning says which.</param>
/// <param name="Warnings">Existing settings that differ from the manifest, which were not changed, and where a default owner placed the integration.</param>
public sealed record IntegrationImportDto(
    Guid? IntegrationId, string IntegrationName, bool CreatedIntegration, bool CreatedTeam, bool CreatedDepartment, bool DefaultOwner,
    IReadOnlyList<ImportedKeyDto> Keys, IReadOnlyList<string> Warnings)
{
    public static IntegrationImportDto Of(ProvisioningResult r) => new(
        r.IntegrationId, r.IntegrationName, r.CreatedIntegration, r.CreatedTeam, r.CreatedDepartment, r.DefaultOwner,
        [.. r.Keys.Select(k => new ImportedKeyDto(k.Name, k.Id, k.Prefix, k.State, k.Secret))], r.Warnings);
}

/// <param name="Id">Null in a preview of a key that would be created.</param>
/// <param name="Secret">Only in the answer to the import that created the key; never again.</param>
public sealed record ImportedKeyDto(string Name, Guid? Id, string? Prefix, ProvisionedKeyState State, string? Secret);

/// <summary>A manifest the admin console offers as a starting point; <see cref="Manifest"/> is the file as written.</summary>
/// <param name="Manifest">The file as written, to edit before previewing.</param>
public sealed record IntegrationPresetDto(string Id, string Title, string? Description, string Manifest);

/// <summary>What a key can be in an integration, for the key form.</summary>
public sealed record IntegrationOptionsDto(IReadOnlyList<string> Scopes, IReadOnlyList<IntegrationRole> Roles);

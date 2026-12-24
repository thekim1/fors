using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Requests;

namespace Fors.AdminApi.Organisation;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

/// <param name="MemberGroups">Values of the identity provider's group claim whose members get this department's scope. Omitted = unchanged; [] clears it.</param>
public sealed record DepartmentRequest(
    [property: Required, StringLength(200)] string Name,
    [property: Required, StringLength(50)] string CostCenterCode,
    bool IsActive = true,
    List<string>? MemberGroups = null) : EditRequest, IValidatableObject
{
    public const int MaxMemberGroups = 50;
    public const int MaxMemberGroupLength = 256;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MemberGroups is not { } groups)
        {
            yield break;
        }
        if (groups.Count > MaxMemberGroups)
        {
            yield return new ValidationResult($"A department can have at most {MaxMemberGroups} member groups.", [nameof(MemberGroups)]);
        }
        if (groups.Any(g => g is null || g.Trim() is not { Length: > 0 and <= MaxMemberGroupLength } trimmed || trimmed.Any(char.IsControl)))
        {
            yield return new ValidationResult($"A member group is 1 to {MaxMemberGroupLength} characters, without control characters.", [nameof(MemberGroups)]);
        }
    }

    /// <summary>Trimmed, without duplicates (compared as the group claim is matched: ignoring case).</summary>
    public List<string>? NormalisedMemberGroups() =>
        MemberGroups is null ? null : [.. MemberGroups.Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <param name="RequestPolicy">Applies to the team's keys. Omitted = unchanged; {} clears it.</param>
/// <param name="Code">Matched against team admins' teamCodes claim. Omitted = unchanged; "" clears it.</param>
public sealed record TeamRequest(
    Guid DepartmentId,
    [property: Required, StringLength(200)] string Name,
    [property: StringLength(1000)] string? Description = null,
    bool IsActive = true,
    RequestPolicy? RequestPolicy = null,
    [property: StringLength(100)] string? Code = null) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var message in RequestPolicy?.Validate() ?? [])
        {
            yield return new ValidationResult(message, [nameof(RequestPolicy)]);
        }
        if (Code is not null && Code.Trim().Any(char.IsControl))
        {
            yield return new ValidationResult("The team code cannot contain control characters.", [nameof(Code)]);
        }
    }
}

/// <param name="MemberGroups">Values of the identity provider's group claim whose members get this department's scope at sign-in.</param>
public sealed record DepartmentDto(Guid Id, string Name, string CostCenterCode, bool IsActive, int TeamCount, DateTimeOffset CreatedAt,
    IReadOnlyList<string> MemberGroups, int Version = 0)
{
    public static DepartmentDto Of(Department d) => new(d.Id, d.Name, d.CostCenterCode, d.IsActive, d.Teams.Count, d.CreatedAt, d.MemberGroups, d.Version);
}

/// <param name="Code">Matched against team admins' teamCodes claim; null = the team has no team admins.</param>
public sealed record TeamDto(Guid Id, Guid DepartmentId, string? DepartmentName, string Name, string? Description, bool IsActive, int KeyCount, DateTimeOffset CreatedAt,
    RequestPolicy? RequestPolicy = null, string? Code = null, int Version = 0)
{
    public static TeamDto Of(Team t) => new(t.Id, t.DepartmentId, t.Department?.Name, t.Name, t.Description, t.IsActive, t.VirtualKeys.Count, t.CreatedAt, t.RequestPolicy, t.Code, t.Version);
}

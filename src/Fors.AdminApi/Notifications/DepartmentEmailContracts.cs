using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;

namespace Fors.AdminApi.Notifications;

/// <param name="Enabled">Whether the department is emailed about its own keys and budgets.</param>
/// <param name="Addresses">Kept while it is off. At least one to turn it on.</param>
public sealed record DepartmentEmailRequest(bool Enabled, [property: Required] List<string> Addresses) : EditRequest, IValidatableObject
{
    public const int MaxAddresses = 20;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Addresses is null)
        {
            yield break; // the attribute says so
        }

        if (Addresses.Count > MaxAddresses || (Enabled && Addresses.Count == 0))
        {
            yield return new ValidationResult($"Enter 1 to {MaxAddresses} email addresses.", [nameof(Addresses)]);
        }
        else if (Addresses.Any(a => !EmailAddresses.IsValid(a?.Trim())))
        {
            yield return new ValidationResult($"\u201c{Addresses.First(a => !EmailAddresses.IsValid(a?.Trim()))}\u201d is not an email address.", [nameof(Addresses)]);
        }
    }
}

/// <param name="ServerReady">Whether a gateway admin has turned email notifications on. Until then nothing is sent, whatever is set here.</param>
/// <param name="LastFailure">Why the last email was refused for these recipients; null once one is delivered, or this is saved.</param>
public sealed record DepartmentEmailDto(
    bool Enabled, IReadOnlyList<string> Addresses, bool ServerReady, DateTimeOffset? UpdatedAt, DateTimeOffset? LastSentAt, EmailFailure? LastFailure, DateTimeOffset? LastFailureAt, int Version = 0);

using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Notifications;

public static class EmailSettingsLimits
{
    public const int MaxLists = 20;
    public const int MaxAddresses = 50;
    public const int MaxNameLength = 100;
}

/// <summary>The mail server; checked alike when it is saved and when it is tried.</summary>
/// <param name="UserName">Empty: the server takes mail without signing in.</param>
/// <param name="Password">null keeps the stored one, which is only sent to the server it was saved for; empty removes it.</param>
/// <param name="ConsoleUrl">This console's address, for the link in emails; empty leaves it out.</param>
public abstract record EmailServerRequest(
    [property: Required(AllowEmptyStrings = true), MaxLength(EmailSettings.MaxHostLength)] string Host,
    [property: Range(1, 65535)] int Port,
    [property: EnumDataType(typeof(EmailSecurity))] EmailSecurity Security,
    [property: MaxLength(EmailSettings.MaxUserNameLength)] string? UserName,
    [property: MaxLength(EmailSettings.MaxPasswordLength)] string? Password,
    [property: Required(AllowEmptyStrings = true), MaxLength(EmailAddresses.MaxLength)] string FromAddress,
    [property: MaxLength(EmailSettings.MaxConsoleUrlLength)] string? ConsoleUrl) : AdminRequest, IValidatableObject
{
    /// <summary>Whether the server must be filled in, not only right where it is.</summary>
    protected abstract bool IsComplete { get; }

    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Host is null || FromAddress is null)
        {
            yield break; // the attributes say so
        }

        if (Host.Trim() is { Length: 0 })
        {
            if (IsComplete)
            {
                yield return new ValidationResult("Enter the mail server's address.", [nameof(Host)]);
            }
        }
        else if (Uri.CheckHostName(Host.Trim()) == UriHostNameType.Unknown)
        {
            yield return new ValidationResult("Enter a host name or an IP address, without a port or https://.", [nameof(Host)]);
        }

        if (FromAddress.Trim() is { Length: 0 } ? IsComplete : !EmailAddresses.IsValid(FromAddress.Trim()))
        {
            yield return new ValidationResult("Enter an email address, such as fors@example.se.", [nameof(FromAddress)]);
        }

        if (Security == EmailSecurity.None && !string.IsNullOrWhiteSpace(UserName))
        {
            yield return new ValidationResult("A user name and password are only sent over TLS. Choose STARTTLS or TLS, or leave the user name empty.", [nameof(Security)]);
        }

        if (!string.IsNullOrWhiteSpace(ConsoleUrl) &&
            !(Uri.TryCreate(ConsoleUrl.Trim(), UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0))
        {
            yield return new ValidationResult("Enter a web address, such as https://fors.example.se, or leave it empty.", [nameof(ConsoleUrl)]);
        }
    }
}

/// <summary>Who is told about what.</summary>
/// <param name="Id">null for a new list. A list keeps its id, so it is not told again about what it knows.</param>
/// <param name="Name">For the administrators, and at the end of each email.</param>
public sealed record EmailRecipientsDto(Guid? Id, [property: Required] string Name, [property: Required] IReadOnlyList<string> Addresses, [property: Required] IReadOnlyList<NotificationTopic> Topics);

public sealed record EmailSettingsRequest(
    bool Enabled, string Host, int Port, EmailSecurity Security, string? UserName, string? Password, string FromAddress, string? ConsoleUrl,
    [property: Required, MaxLength(EmailSettingsLimits.MaxLists)] List<EmailRecipientsDto> Recipients)
    : EmailServerRequest(Host, Port, Security, UserName, Password, FromAddress, ConsoleUrl)
{
    protected override bool IsComplete => Enabled;

    public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var error in base.Validate(validationContext))
        {
            yield return error;
        }

        if (Recipients is null)
        {
            yield break;
        }

        if (Enabled && Recipients.Count == 0)
        {
            yield return new ValidationResult("Add at least one list of recipients, or turn email notifications off.", [nameof(Recipients)]);
        }

        for (var i = 0; i < Recipients.Count; i++)
        {
            foreach (var (error, field) in Errors(Recipients[i]))
            {
                yield return new ValidationResult(error, [$"{nameof(Recipients)}[{i}].{field}"]);
            }
        }

        if (Recipients.Where(r => r?.Id is not null).GroupBy(r => r.Id).Any(g => g.Count() > 1))
        {
            yield return new ValidationResult("Two lists have the same id.", [nameof(Recipients)]);
        }
    }

    private static IEnumerable<(string Error, string Field)> Errors(EmailRecipientsDto? list)
    {
        if (list is null || string.IsNullOrWhiteSpace(list.Name) || list.Name.Trim().Length > EmailSettingsLimits.MaxNameLength)
        {
            yield return ($"Enter a name of at most {EmailSettingsLimits.MaxNameLength} characters.", nameof(EmailRecipientsDto.Name));
        }

        if (list?.Addresses is not { Count: > 0 and <= EmailSettingsLimits.MaxAddresses })
        {
            yield return ($"Enter 1 to {EmailSettingsLimits.MaxAddresses} email addresses.", nameof(EmailRecipientsDto.Addresses));
        }
        else if (list.Addresses.FirstOrDefault(a => !EmailAddresses.IsValid(a?.Trim())) is { } wrong)
        {
            yield return ($"\u201c{wrong}\u201d is not an email address.", nameof(EmailRecipientsDto.Addresses));
        }

        if (list?.Topics is not { Count: > 0 } topics || topics.Any(t => !Enum.IsDefined(t)))
        {
            yield return ("Choose at least one thing to be told about.", nameof(EmailRecipientsDto.Topics));
        }
    }
}

/// <summary>Sends a test with these values, saved or not.</summary>
public sealed record EmailTestRequest(
    [property: Required, MaxLength(EmailAddresses.MaxLength)] string To,
    string Host, int Port, EmailSecurity Security, string? UserName, string? Password, string FromAddress, string? ConsoleUrl)
    : EmailServerRequest(Host, Port, Security, UserName, Password, FromAddress, ConsoleUrl)
{
    protected override bool IsComplete => true;

    public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var error in base.Validate(validationContext))
        {
            yield return error;
        }

        if (!EmailAddresses.IsValid(To?.Trim()))
        {
            yield return new ValidationResult("Enter the email address to send the test to.", [nameof(To)]);
        }
    }
}

/// <param name="Host">Empty until it is set.</param>
/// <param name="PasswordSet">Whether a password is stored; the password itself is never returned.</param>
/// <param name="LastFailure">Why the last email was not delivered, or not to everyone; null once one is, or the settings are saved.</param>
public sealed record EmailSettingsDto(
    bool Enabled, string Host, int Port, EmailSecurity Security, string? UserName, bool PasswordSet, string FromAddress, string? ConsoleUrl,
    IReadOnlyList<EmailRecipientsDto> Recipients, DateTimeOffset? UpdatedAt, DateTimeOffset? LastSentAt, EmailFailure? LastFailure, DateTimeOffset? LastFailureAt);

/// <param name="Sent">The mail server took the message. It can still be stopped on the way.</param>
/// <param name="StatusCode">The mail server's SMTP status code, when it refused with one.</param>
public sealed record EmailTestDto(bool Sent, EmailFailure? Failure, int? StatusCode);

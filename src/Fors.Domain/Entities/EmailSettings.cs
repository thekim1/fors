namespace Fors.Domain.Entities;

/// <summary>
/// Email notifications as set under <i>Settings &gt; Email notifications</i>: the mail server and who is told about what. One row
/// (<see cref="SingletonId"/>). Only the admin API reads it.
/// </summary>
public sealed class EmailSettings : IVersioned
{
    public const int SingletonId = 1;
    public const int MaxHostLength = 253;
    public const int MaxUserNameLength = 320;
    public const int MaxPasswordLength = 500;
    public const int MaxEncryptedPasswordLength = 4000;
    public const int MaxConsoleUrlLength = 500;

    public int Id { get; set; } = SingletonId;

    public int Version { get; set; }

    public bool Enabled { get; set; }

    public string Host { get; set; } = "";

    public int Port { get; set; } = 587;

    public EmailSecurity Security { get; set; } = EmailSecurity.StartTls;

    /// <summary>Null: the server takes mail without signing in.</summary>
    public string? UserName { get; set; }

    public string? EncryptedPassword { get; set; }

    public string FromAddress { get; set; } = "";

    /// <summary>The admin console's address for the link in emails, without a trailing slash; null leaves the link out.</summary>
    public string? ConsoleUrl { get; set; }

    public List<EmailRecipients> Recipients { get; set; } = [];

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>Why the last email was not delivered; null once one is, or the settings are saved.</summary>
    public EmailFailure? LastFailure { get; set; }

    public DateTimeOffset? LastFailureAt { get; set; }

    /// <summary>One admin API instance is sending until then at most; null when none is.</summary>
    public DateTimeOffset? RunningUntil { get; set; }
}

/// <summary>A list of addresses that is told about the same things. <paramref name="Id"/> stays when the list is renamed or changed.</summary>
public sealed record EmailRecipients(Guid Id, string Name, IReadOnlyList<string> Addresses, IReadOnlyList<NotificationTopic> Topics);

/// <summary>
/// That a list of recipients has been told about something, so that it is told once. Removed when the thing has been gone for a while.
/// Holds no address and no text.
/// </summary>
public sealed class EmailNotification
{
    /// <summary><see cref="EmailRecipients.Id"/>, or the department's id for a department's own recipients.</summary>
    public Guid RecipientsId { get; set; }

    /// <summary>The kind of the <i>Needs attention</i> item, by name.</summary>
    public string Kind { get; set; } = "";

    /// <summary>What the item is about: a provider, model, route, rule, key or budget alert.</summary>
    public Guid ItemId { get; set; }

    /// <summary>The highest severity told; a higher one is news.</summary>
    public int Severity { get; set; }

    /// <summary>The models told, for an item about several; another one is news.</summary>
    public List<string> Models { get; set; } = [];

    public DateTimeOffset NotifiedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }
}

using System.Text.Json.Serialization;

namespace Fors.Domain;

/// <summary>How the connection to the mail server is protected.</summary>
public enum EmailSecurity
{
    /// <summary>Starts in plain text and must switch to TLS before anything is sent; usually port 587 or 25.</summary>
    StartTls = 0,

    /// <summary>TLS from the first byte; usually port 465.</summary>
    Tls = 1,

    /// <summary>No encryption, for a relay on the internal network; never with a password.</summary>
    None = 2,
}

/// <summary>What a list of recipients can be told about: groups of what <i>Needs attention</i> shows. Stored by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NotificationTopic>))]
public enum NotificationTopic
{
    /// <summary>A rejected credential, an account out of credit or an open circuit.</summary>
    Providers = 0,

    /// <summary>A budget or token quota passed a threshold.</summary>
    Budgets = 1,

    /// <summary>A route or routing rule fails, is ignored or needs an owner.</summary>
    Routing = 2,

    /// <summary>A model is no longer offered, or retires soon.</summary>
    Models = 3,

    /// <summary>A key expires soon.</summary>
    Keys = 4,

    /// <summary>Models without a price, whose cost is not counted.</summary>
    Prices = 5,
}

/// <summary>Why an email was not delivered. Stored by name; never the server's own text.</summary>
public enum EmailFailure
{
    /// <summary>No connection: a wrong address or port, or a firewall.</summary>
    ConnectionFailed = 0,

    /// <summary>The server did not answer in time.</summary>
    TimedOut = 1,

    /// <summary>The server does not offer TLS this way, or its certificate is not trusted.</summary>
    TlsFailed = 2,

    /// <summary>The user name or password was refused, or the server has no sign-in.</summary>
    SignInRefused = 3,

    /// <summary>The server does not let this sender address send.</summary>
    SenderRefused = 4,

    /// <summary>The server refused one or more recipients.</summary>
    RecipientsRefused = 5,

    /// <summary>The server refused the message, or answered in a way that is not SMTP.</summary>
    MessageRefused = 6,

    /// <summary>The stored password cannot be read with today's key ring; it must be entered again.</summary>
    PasswordUnreadable = 7,
}

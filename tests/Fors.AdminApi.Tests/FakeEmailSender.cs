using Fors.AdminApi.Notifications;

namespace Fors.AdminApi.Tests;

/// <summary>Keeps what would have been sent, and answers as told.</summary>
public sealed class FakeEmailSender : IEmailSender
{
    public List<(EmailServer Server, EmailMessage Message)> Sent { get; } = [];

    /// <summary>What the mail server says to a message; it takes everything unless a test says otherwise.</summary>
    public Func<EmailMessage, EmailResult> Answer { get; set; } = Accept;

    public static EmailResult Accept(EmailMessage message) => new(true);

    public Task<EmailResult> SendAsync(EmailServer server, EmailMessage message, CancellationToken ct)
    {
        Sent.Add((server, message));
        return Task.FromResult(Answer(message));
    }
}

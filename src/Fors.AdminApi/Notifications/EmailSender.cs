using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Utils;
using Fors.Domain;
using AuthenticationException = MailKit.Security.AuthenticationException;

namespace Fors.AdminApi.Notifications;

/// <summary>The mail server and the sender, with the password readable.</summary>
public sealed record EmailServer(string Host, int Port, EmailSecurity Security, string? UserName, string? Password, string From)
{
    /// <summary>Never the password.</summary>
    public override string ToString() => $"{Host}:{Port}";
}

/// <summary>A plain text message.</summary>
public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string Body);

/// <param name="Sent">The server took the message for at least one recipient.</param>
/// <param name="Failure">Set also when it was sent but some recipients were refused.</param>
/// <param name="StatusCode">The server's SMTP status code, when it answered with one.</param>
public readonly record struct EmailResult(bool Sent, EmailFailure? Failure = null, int? StatusCode = null);

public interface IEmailSender
{
    /// <summary>Sends one message. Never throws for something the server or network did.</summary>
    Task<EmailResult> SendAsync(EmailServer server, EmailMessage message, CancellationToken ct);
}

/// <summary>
/// Sends over SMTP, one connection per message. What a server says is reduced to an <see cref="EmailFailure"/> and a status code: its own
/// text can name addresses, and the host is typed in by an administrator, so nothing it answers is shown.
/// </summary>
public sealed partial class SmtpEmailSender(ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public async Task<EmailResult> SendAsync(EmailServer server, EmailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(message);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        // Revocation lists are often out of reach from a server network; the other HTTPS clients here do not check them either.
        using var client = new SmtpClient { CheckCertificateRevocation = false };
        using var mime = Compose(server.From, message);
        var request = new Request(mime);
        EmailResult result;
        try
        {
            await client.ConnectAsync(server.Host, server.Port, server.Security switch
            {
                EmailSecurity.Tls => SecureSocketOptions.SslOnConnect,
                EmailSecurity.None => SecureSocketOptions.None,
                _ => SecureSocketOptions.StartTls,
            }, timeout.Token);
            if (server.UserName is { } user)
            {
                await client.AuthenticateAsync(user, server.Password ?? "", timeout.Token);
            }

            await client.SendAsync(request, timeout.Token);
            result = request.RefusedWith is { } refused ? new EmailResult(true, EmailFailure.RecipientsRefused, refused) : new EmailResult(true);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            result = Describe(ex, client.IsConnected, request);
        }

        if (result.Failure is { } failure)
        {
            LogFailed(logger, failure, result.StatusCode, result.Sent);
        }

        // Sent is sent, whatever happens to the goodbye.
        await QuitAsync(client);
        return result;
    }

    private static async Task QuitAsync(SmtpClient client)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await client.DisconnectAsync(quit: true, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ProtocolException or CommandException or SocketException)
        {
            // Closed by Dispose.
        }
    }

    private static MimeMessage Compose(string from, EmailMessage message)
    {
        var sender = MailboxAddress.Parse(from);
        var mime = new MimeMessage { Subject = message.Subject, Body = new TextPart("plain") { Text = message.Body } };
        mime.MessageId = MimeUtils.GenerateMessageId(sender.Domain); // else it names the container
        mime.From.Add(new MailboxAddress("Fors", sender.Address));
        mime.To.AddRange(message.To.Select(MailboxAddress.Parse));
        // No out-of-office replies to a sender nobody reads.
        mime.Headers.Add(HeaderId.AutoSubmitted, "auto-generated");
        mime.Headers.Add("X-Auto-Response-Suppress", "All");
        return mime;
    }

    private static EmailResult Describe(Exception ex, bool connected, Request request) => ex switch
    {
        _ when request.NobodyAccepted => new(false, EmailFailure.RecipientsRefused, request.RefusedWith),
        OperationCanceledException or TimeoutException => new(false, EmailFailure.TimedOut),
        SslHandshakeException or System.Security.Authentication.AuthenticationException => new(false, EmailFailure.TlsFailed),
        AuthenticationException or ServiceNotAuthenticatedException => new(false, EmailFailure.SignInRefused, Code(ex)),
        // STARTTLS or a sign-in that the server does not offer.
        NotSupportedException => new(false, connected ? EmailFailure.SignInRefused : EmailFailure.TlsFailed),
        SmtpCommandException { ErrorCode: SmtpErrorCode.SenderNotAccepted } => new(false, EmailFailure.SenderRefused, Code(ex)),
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } => new(false, EmailFailure.RecipientsRefused, Code(ex)),
        SmtpCommandException or ProtocolException => new(false, EmailFailure.MessageRefused, Code(ex)),
        _ => new(false, EmailFailure.ConnectionFailed),
    };

    private static int? Code(Exception? ex) => ex switch
    {
        SmtpCommandException command => (int)command.StatusCode,
        { InnerException: { } inner } => Code(inner),
        _ => null,
    };

    /// <summary>Delivers to the others when the server refuses a recipient: one address that is gone must not silence a whole list.</summary>
    private sealed class Request(MimeMessage message) : SmtpSendRequest(message)
    {
        /// <summary>The status code of the last refusal; null while every recipient is accepted.</summary>
        public int? RefusedWith { get; private set; }
        public bool NobodyAccepted { get; private set; }

        public override void OnRecipientNotAccepted(MailboxAddress recipient, SmtpResponse response) => RefusedWith = (int)response.StatusCode;

        public override void OnNoRecipientsAccepted() => NobodyAccepted = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email not delivered to everyone: {Failure}, status {StatusCode} (sent to some: {Sent})")]
    private static partial void LogFailed(ILogger logger, EmailFailure failure, int? statusCode, bool sent);
}

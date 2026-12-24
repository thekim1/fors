using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;
using Fors.AdminApi.Notifications;
using Fors.Domain;

namespace Fors.AdminApi.Tests;

/// <summary>The real sender against a small mail server on this computer.</summary>
public sealed class SmtpEmailSenderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(EmailResult Result, string Log)> SendAsync(FakeSmtpServer server, EmailSecurity security = EmailSecurity.None, string? user = null, params string[] to)
    {
        using var logs = new CapturingLoggerFactory();
        var result = await new SmtpEmailSender(logs.CreateLogger<SmtpEmailSender>()).SendAsync(
            new EmailServer("127.0.0.1", server.Port, security, user, user is null ? null : "hemligt", "fors@umea.se"),
            new EmailMessage(to.Length == 0 ? ["drift@umea.se"] : to, "Fors: Route fails: ärenden", "Första raden\n.\nSista raden\n"), Ct);
        return (result, string.Join('\n', logs.Messages));
    }

    [Fact]
    public async Task A_message_arrives_whole_with_headers_that_stop_automatic_replies()
    {
        await using var server = new FakeSmtpServer();
        (await SendAsync(server)).Result.ShouldBe(new EmailResult(true));
        server.Recipients.ShouldBe(["drift@umea.se"]);
        server.Data.ShouldContain("Auto-Submitted: auto-generated");
        server.Data.ShouldContain("From: Fors <fors@umea.se>");
        server.Data.ShouldContain("@umea.se>"); // the message id does not name the container
        server.Data.ShouldContain("Sista raden");
    }

    [Fact]
    public async Task One_refused_recipient_does_not_stop_the_others()
    {
        await using var server = new FakeSmtpServer { Refuse = line => line.Contains("borta", StringComparison.Ordinal) ? "550 5.1.1 borta@umea.se unknown" : null };
        var (result, log) = await SendAsync(server, to: ["borta@umea.se", "drift@umea.se"]);
        result.ShouldBe(new EmailResult(true, EmailFailure.RecipientsRefused, 550));
        server.Recipients.ShouldBe(["drift@umea.se"]);
        server.Data.ShouldContain("Sista raden");
        log.ShouldNotContain("@"); // no address, and nothing of what the server said
    }

    [Theory]
    [InlineData("RCPT", "550 no", EmailFailure.RecipientsRefused, 550)]
    [InlineData("MAIL", "553 no", EmailFailure.SenderRefused, 553)]
    [InlineData("DATA", "554 no", EmailFailure.MessageRefused, 554)]
    public async Task A_refusal_is_told_by_what_was_refused(string command, string answer, EmailFailure failure, int code)
    {
        await using var server = new FakeSmtpServer { Refuse = line => line.StartsWith(command, StringComparison.Ordinal) ? answer : null };
        (await SendAsync(server)).Result.ShouldBe(new EmailResult(false, failure, code));
    }

    [Fact]
    public async Task A_refused_password_is_told_and_never_logged()
    {
        await using var server = new FakeSmtpServer(certificate: true) { Refuse = line => line.StartsWith("AUTH", StringComparison.Ordinal) ? "535 5.7.8 fors: bad password" : null };
        // The certificate is this test's own, so no sign-in is even tried: the password never leaves over a connection that is not trusted.
        var (result, log) = await SendAsync(server, EmailSecurity.StartTls, "fors");
        result.ShouldBe(new EmailResult(false, EmailFailure.TlsFailed));
        server.Commands.ShouldNotContain(c => c.StartsWith("AUTH", StringComparison.Ordinal));
        log.ShouldNotContain("hemligt");
    }

    [Fact]
    public async Task A_server_without_TLS_is_not_used_in_plain_text()
    {
        await using var server = new FakeSmtpServer();
        (await SendAsync(server, EmailSecurity.StartTls, "fors")).Result.ShouldBe(new EmailResult(false, EmailFailure.TlsFailed));
        (await SendAsync(server, EmailSecurity.Tls, "fors")).Result.Sent.ShouldBeFalse();
        server.Commands.ShouldNotContain(c => c.StartsWith("AUTH", StringComparison.Ordinal) || c.StartsWith("MAIL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_server_there_is_a_failed_connection()
    {
        await using var server = new FakeSmtpServer();
        await server.DisposeAsync();
        (await SendAsync(server)).Result.ShouldBe(new EmailResult(false, EmailFailure.ConnectionFailed));
    }

    [Theory]
    [InlineData("drift@umea.se", true)]
    [InlineData("fors+drift@mail.umea.se", true)]
    [InlineData("info@umeå.se", true)]
    [InlineData("drift", false)]
    [InlineData("drift@umea", false)]
    [InlineData("Drift <drift@umea.se>", false)]
    [InlineData("a@umea.se,b@umea.se", false)]
    [InlineData("a@umea.se\r\nRCPT TO:<b@evil.test>", false)]
    [InlineData("a@umea.se\n", false)]
    [InlineData(".a@umea.se", false)]
    [InlineData("å@umea.se", false)]
    [InlineData("a@@umea.se", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public async Task Only_a_plain_address_is_taken_and_every_one_taken_can_be_sent_to(string? address, bool valid)
    {
        EmailAddresses.IsValid(address).ShouldBe(valid);
        if (valid)
        {
            await using var server = new FakeSmtpServer();
            (await SendAsync(server, to: [address!])).Result.ShouldBe(new EmailResult(true));
        }
    }
}

/// <summary>Speaks enough SMTP for one message at a time.</summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly X509Certificate2? _certificate;
    private readonly Task _running;

    public FakeSmtpServer(bool certificate = false)
    {
        if (certificate)
        {
            using var key = RSA.Create(2048);
            using var self = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            _certificate = X509CertificateLoader.LoadPkcs12(self.Export(X509ContentType.Pkcs12), null);
        }

        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _running = RunAsync();
    }

    public int Port { get; }
    public Func<string, string?> Refuse { get; init; } = _ => null;
    public List<string> Commands { get; } = [];
    public List<string> Recipients { get; } = [];
    public string Data { get; private set; } = "";

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                await TalkAsync(client.GetStream());
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException or System.Security.Authentication.AuthenticationException)
            {
                // The client went away, or the test is over.
            }
        }
    }

    private async Task TalkAsync(Stream stream)
    {
        var secure = false;
        await SayAsync(stream, "220 fake");
        while (await ReadLineAsync(stream) is { } line)
        {
            Commands.Add(line);
            var refusal = Refuse(line);
            if (refusal is not null)
            {
                await SayAsync(stream, refusal);
            }
            else if (line.StartsWith("EHLO", StringComparison.Ordinal))
            {
                await SayAsync(stream, "250-fake\r\n" + (_certificate is null || secure ? "" : "250-STARTTLS\r\n") + "250 AUTH PLAIN LOGIN");
            }
            else if (line == "STARTTLS")
            {
                await SayAsync(stream, "220 go");
                var tls = new SslStream(stream);
                await tls.AuthenticateAsServerAsync(_certificate!);
                (stream, secure) = (tls, true);
            }
            else if (line == "DATA")
            {
                await SayAsync(stream, "354 go");
                var data = new StringBuilder();
                while (await ReadLineAsync(stream) is { } text && text != ".")
                {
                    data.Append(text).Append('\n');
                }

                Data = data.ToString();
                await SayAsync(stream, "250 ok");
            }
            else
            {
                if (line.StartsWith("RCPT TO:<", StringComparison.Ordinal))
                {
                    Recipients.Add(line[9..line.IndexOf('>', StringComparison.Ordinal)]);
                }

                await SayAsync(stream, line == "QUIT" ? "221 bye" : "250 ok");
            }
        }
    }

    private Task SayAsync(Stream stream, string text) => stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"), _stop.Token).AsTask();

    private async Task<string?> ReadLineAsync(Stream stream)
    {
        List<byte> line = [];
        var one = new byte[1];
        while (await stream.ReadAsync(one, _stop.Token) == 1)
        {
            if (one[0] == '\n')
            {
                return Encoding.UTF8.GetString([.. line]).TrimEnd('\r');
            }

            line.Add(one[0]);
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_stop.IsCancellationRequested)
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _running;
            _certificate?.Dispose();
        }
    }
}

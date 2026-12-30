using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Gateway.Tests;

/// <summary>An address an admin enters must not reach the metadata service, the machine itself or what the operator rules out.</summary>
public sealed class ProviderAddressPolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ProviderAddressPolicy Production(ProviderAddressOptions? options = null) => new(options ?? new ProviderAddressOptions(), isProduction: true);

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("https://127.0.0.1:8099")]
    [InlineData("https://2130706433:8099")] // decimal loopback
    [InlineData("https://0x7f.1/")]
    [InlineData("https://[::1]:8099")]
    [InlineData("https://[::ffff:169.254.169.254]")]
    [InlineData("https://[::ffff:7f00:1]")]
    [InlineData("https://[64:ff9b::a9fe:a9fe]")]
    [InlineData("https://[2002:7f00:1::]")]
    [InlineData("https://[::ffff:0:7f00:1]")]
    [InlineData("https://[64:ff9b:1::a9fe:a9fe]")]
    [InlineData("https://[64:ff9b:1:a9fe:a9:fe00::]")]
    [InlineData("https://[2606:4700::5efe:a9fe:a9fe]")]
    [InlineData("https://[2001::1]")]
    [InlineData("https://[100::1]")]
    [InlineData("https://[fe80::1]")]
    [InlineData("https://[fd00:ec2::254]")]
    [InlineData("https://0.0.0.0")]
    [InlineData("https://[::]")]
    [InlineData("https://100.100.100.200")]
    [InlineData("https://168.63.129.16")]
    [InlineData("https://224.0.0.1")]
    [InlineData("https://255.255.255.255")]
    [InlineData("https://localhost:5432")]
    [InlineData("https://LOCALHOST.")]
    [InlineData("https://db.localhost")]
    public void Addresses_no_provider_is_at_are_refused(string address) => Production().Problem(new Uri(address)).ShouldNotBeNull();

    [Theory]
    [InlineData("https://api.openai.com/v1")]
    [InlineData("https://93.184.216.34")]
    [InlineData("https://[2606:4700::1111]")]
    [InlineData("https://[64:ff9b:1::5db8:d822]")] // a public IPv4 address behind a network's own NAT64
    [InlineData("https://10.1.2.3:8000/v1")] // on-prem
    [InlineData("https://192.168.1.20")]
    [InlineData("https://[fd12:3456::1]")]
    public void Public_and_private_addresses_are_allowed(string address) => Production().Problem(new Uri(address)).ShouldBeNull();

    [Theory]
    [InlineData("https://10.1.2.3")]
    [InlineData("https://172.31.0.1")]
    [InlineData("https://192.168.1.20")]
    [InlineData("https://100.64.0.1")]
    [InlineData("https://[fd12:3456::1]")]
    [InlineData("https://[::ffff:10.0.0.1]")]
    public void Private_addresses_can_be_ruled_out(string address) =>
        Production(new ProviderAddressOptions { AllowPrivate = false }).Problem(new Uri(address)).ShouldNotBeNull();

    [Fact]
    public void The_machine_itself_is_allowed_outside_production_or_when_asked_for()
    {
        var address = new Uri("http://localhost:5090/v1");
        new ProviderAddressPolicy(new ProviderAddressOptions(), isProduction: false).Problem(address).ShouldBeNull();
        new ProviderAddressPolicy(new ProviderAddressOptions { AllowLoopback = false }, isProduction: false).Problem(address).ShouldNotBeNull();
        Production(new ProviderAddressOptions { AllowLoopback = true }).Problem(address).ShouldBeNull();
        new ProviderAddressPolicy(new ProviderAddressOptions(), isProduction: false).Problem(new Uri("http://169.254.169.254")).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", true)]
    [InlineData("https://API.OpenAI.com/v1", true)]
    [InlineData("https://res.openai.azure.com", true)]
    [InlineData("https://a.b.openai.azure.com", true)]
    [InlineData("https://openai.azure.com", false)]
    [InlineData("https://evilopenai.azure.com", false)]
    [InlineData("https://api.openai.com.evil.example", false)]
    [InlineData("https://10.0.0.5", true)]
    [InlineData("https://10.0.0.6", false)]
    [InlineData("https://oauth2.googleapis.com/token", true)] // Vertex AI's tokens, which no admin enters
    public void With_a_list_only_its_hosts_are_allowed(string address, bool allowed) =>
        (Production(new ProviderAddressOptions { AllowedHosts = "api.openai.com, *.openai.azure.com,10.0.0.5" }).Problem(new Uri(address)) is null).ShouldBe(allowed);

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("api.openai.com, *.openai.azure.com;10.0.0.5 fd12::1,*", true)]
    [InlineData("modell.umeå.example", true)]
    [InlineData(",", false)]
    [InlineData("https://api.openai.com", false)]
    [InlineData("api.openai.com:443", false)]
    [InlineData("api.openai.com.", false)]
    [InlineData("api.openai.com/v1", false)]
    [InlineData("api.*.com", false)]
    public void An_entry_that_no_host_would_match_is_refused_at_the_start(string? hosts, bool valid)
    {
        var options = new ProviderAddressOptions { AllowedHosts = hosts };
        options.Validate(new ValidationContext(options)).Any().ShouldBe(!valid);
    }

    [Fact]
    public void International_names_match_in_either_form()
    {
        foreach (var hosts in new[] { "modell.umeå.example", "modell.xn--ume-wla.example" })
        {
            var policy = Production(new ProviderAddressOptions { AllowedHosts = hosts });
            policy.Problem(new Uri("https://modell.umeå.example/v1")).ShouldBeNull();
            policy.Problem(new Uri("https://modell.xn--ume-wla.example/v1")).ShouldBeNull();
        }
    }

    [Fact]
    public async Task A_name_is_judged_by_what_it_resolves_to_when_it_is_called()
    {
        using var server = new Listener();
        // A harmless name, as saved; DNS answers with the machine itself.
        var policy = new ProviderAddressPolicy(new ProviderAddressOptions(), isProduction: true, (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback, IPAddress.Parse("169.254.169.254")]));
        policy.Problem(new Uri($"http://provider.example:{server.Port}")).ShouldBeNull();

        var failure = await SendAsync(policy, $"http://provider.example:{server.Port}/v1");

        failure.ShouldBeSameAs(ProviderFailure.AddressNotAllowed);
        failure.Kind.ShouldBe(FailureKind.ProviderConfig); // another provider is tried
        failure.CountsAgainstCircuit.ShouldBeFalse();
        server.Connections.ShouldBe(0);
    }

    [Fact]
    public async Task The_connection_goes_to_the_address_that_was_checked()
    {
        using var server = new Listener();
        var lookups = 0;
        // The second answer would be another address (DNS rebinding): there is no second lookup.
        var policy = new ProviderAddressPolicy(new ProviderAddressOptions(), isProduction: false, (_, _) =>
            Task.FromResult<IPAddress[]>(++lookups == 1 ? [IPAddress.Parse("169.254.169.254"), IPAddress.Loopback] : [IPAddress.Parse("169.254.169.254")]));

        using var client = new HttpClient(policy.Guard(new SocketsHttpHandler { UseProxy = false }));
        (await client.GetStringAsync(new Uri($"http://provider.example:{server.Port}/"), Ct)).ShouldBe("ok");
        lookups.ShouldBe(1);
        server.Host.ShouldBe($"provider.example:{server.Port}");
    }

    [Fact]
    public async Task Through_a_proxy_the_proxy_may_be_anywhere_and_the_target_is_still_checked_by_host()
    {
        using var proxy = new Listener();
        var policy = Production();
        using var client = new HttpClient(policy.Guard(new SocketsHttpHandler { UseProxy = true, Proxy = new WebProxy($"http://127.0.0.1:{proxy.Port}") }));

        (await client.GetStringAsync(new Uri("http://provider.example/v1"), Ct)).ShouldBe("ok");
        proxy.Connections.ShouldBe(1);
        var refused = await Should.ThrowAsync<HttpRequestException>(() => client.GetStringAsync(new Uri("http://169.254.169.254/latest"), Ct));
        ProviderAddressException.In(refused).ShouldNotBeNull();
        proxy.Connections.ShouldBe(1);
    }

    [Fact]
    public async Task Through_a_proxy_the_tunnel_for_https_goes_to_the_proxy_wherever_it_is()
    {
        using var proxy = new Listener();
        // The proxy is on loopback and private addresses are ruled out: neither rule is about the proxy.
        var policy = Production(new ProviderAddressOptions { AllowPrivate = false });
        using var client = new HttpClient(policy.Guard(new SocketsHttpHandler { UseProxy = true, Proxy = new WebProxy($"http://127.0.0.1:{proxy.Port}") }));

        // The listener speaks no TLS, so the call fails after the tunnel was asked for.
        var failed = await Should.ThrowAsync<HttpRequestException>(() => client.GetStringAsync(new Uri("https://provider.example/v1"), Ct));
        ProviderAddressException.In(failed).ShouldBeNull();
        proxy.Connections.ShouldBe(1);
        proxy.Host.ShouldBe("provider.example:443");

        var refused = await Should.ThrowAsync<HttpRequestException>(() => client.GetStringAsync(new Uri("https://10.0.0.5/v1"), Ct));
        ProviderAddressException.In(refused).ShouldNotBeNull();
        proxy.Connections.ShouldBe(1);
    }

    [Fact]
    public async Task Live_audio_is_refused_the_same_way()
    {
        using var http = new ProviderHttpClient(Production());
        var call = new RealtimeCall(new ProviderAccount { Name = "p", Type = ProviderType.OpenAICompatible, BaseUrl = "https://127.0.0.1:1/v1" },
            new ModelDeployment { Name = "m", UpstreamModel = "m" }, GatewayEndpoint.Realtime, "key", [], []);
        (await new RealtimeConnector(http).ConnectAsync(call, Ct)).ShouldBe((null, ProviderFailure.AddressNotAllowed));
    }

    private static async Task<ProviderFailure> SendAsync(ProviderAddressPolicy policy, string baseUrl)
    {
        using var http = new ProviderHttpClient(policy.Guard(new SocketsHttpHandler { UseProxy = false }));
        var call = new ProviderCall(
            new ProviderAccount { Name = "test", BaseUrl = baseUrl, Type = ProviderType.OpenAICompatible }, new ModelDeployment { Name = "test", UpstreamModel = "test" },
            GatewayEndpoint.ChatCompletions, new JsonObject { ["model"] = "test" }, false, "secret", false);
        return (await new OpenAICompatibleAdapter(http).SendAsync(call, Ct)).ShouldBeOfType<ProviderFailure>();
    }

    /// <summary>Answers every request on loopback with "ok" and counts the connections.</summary>
    private sealed class Listener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public Listener()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Connections { get; private set; }
        public string? Host { get; private set; }

        public void Dispose() => _listener.Dispose();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    Connections++;
                    using var reader = new StreamReader(client.GetStream(), leaveOpen: true);
                    while (await reader.ReadLineAsync() is { Length: > 0 } line)
                    {
                        if (line.StartsWith("Host: ", StringComparison.OrdinalIgnoreCase)) { Host = line[6..]; }
                    }

                    await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray());
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or IOException)
            {
                // The test is over.
            }
        }
    }
}

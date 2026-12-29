using System.Net;
using System.Net.Sockets;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Which addresses a provider may have (docs/network-and-ports.md, "Which addresses a provider may have"). The same values
/// belong in the gateway, which calls the providers, and the admin API, which lists their models.
/// </summary>
public sealed class ProviderAddressOptions
{
    public const string SectionName = "ProviderAddresses";

    /// <summary>
    /// Host names a provider may be at, separated by commas or spaces; <c>*.example.com</c> is every name below example.com.
    /// Empty: any host.
    /// </summary>
    public string? AllowedHosts { get; set; }

    /// <summary>
    /// Whether a provider may be at a private address (10/8, 172.16/12, 192.168/16, 100.64/10, fc00::/7), as an on-prem server or
    /// a private endpoint in the cloud is.
    /// </summary>
    public bool AllowPrivate { get; set; } = true;

    /// <summary>Whether a provider may be on the machine itself. Null: only outside Production.</summary>
    public bool? AllowLoopback { get; set; }
}

/// <summary>The address of a provider is one that must not be called. The message holds no address.</summary>
public sealed class ProviderAddressException(string message) : Exception(message)
{
    /// <summary>The refusal behind <paramref name="exception"/>: HTTP and WebSocket clients wrap what a handler throws.</summary>
    public static ProviderAddressException? In(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is ProviderAddressException refused) { return refused; }
        }

        return null;
    }
}

/// <summary>
/// Keeps an address an admin enters from reaching what no provider is at: the cloud's metadata service, the machine itself and,
/// if so configured, the private network or any host outside a list. A host name is judged by the addresses it resolves to when
/// the connection is made, and the connection goes to the address that was judged, so DNS cannot answer differently in between.
/// </summary>
public sealed class ProviderAddressPolicy
{
    private static readonly IPNetwork[] Private =
    [
        IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("fc00::/7"), IPNetwork.Parse("fec0::/10"),
    ];

    /// <summary>Link-local (where clouds have their metadata service), "this" network, multicast and reserved; and the metadata addresses elsewhere.</summary>
    private static readonly IPNetwork[] Never =
    [
        IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("224.0.0.0/4"), IPNetwork.Parse("240.0.0.0/4"),
        IPNetwork.Parse("fe80::/10"), IPNetwork.Parse("ff00::/8"), IPNetwork.Parse("::/128"),
        IPNetwork.Parse("fd00:ec2::/32"), IPNetwork.Parse("fd20:ce::254/128"), // AWS, Google Cloud
        IPNetwork.Parse("100.100.100.200/32"), IPNetwork.Parse("168.63.129.16/32"), IPNetwork.Parse("192.0.0.192/32"), // Alibaba Cloud, Azure, Oracle Cloud
    ];

    private static readonly IPNetwork Loopback4 = IPNetwork.Parse("127.0.0.0/8");
    private static readonly IPNetwork Nat64 = IPNetwork.Parse("64:ff9b::/96");
    private static readonly IPNetwork SixToFour = IPNetwork.Parse("2002::/16");
    private static readonly IPNetwork Compatible4 = IPNetwork.Parse("::/96");

    /// <summary>What the gateway calls by itself for a provider, whatever address the admin entered.</summary>
    private const string GoogleTokenHost = "oauth2.googleapis.com";

    private readonly string[] _hosts;
    private readonly bool _allowPrivate;
    private readonly bool _allowLoopback;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

    public ProviderAddressPolicy(ProviderAddressOptions options, bool isProduction)
        : this(options, isProduction, Dns.GetHostAddressesAsync)
    {
    }

    internal ProviderAddressPolicy(ProviderAddressOptions options, bool isProduction, Func<string, CancellationToken, Task<IPAddress[]>> resolve)
    {
        ArgumentNullException.ThrowIfNull(options);
        _hosts = (options.AllowedHosts ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _allowPrivate = options.AllowPrivate;
        _allowLoopback = options.AllowLoopback ?? !isProduction;
        _resolve = resolve;
    }

    /// <summary>Why <paramref name="uri"/> must not be called, from its host alone (a name is not resolved here); null when it may.</summary>
    public string? Problem(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var host = uri.IdnHost.TrimEnd('.');
        if (_hosts.Length > 0 && !IsListed(host))
        {
            return "The address is not one of the hosts this installation allows for providers (ProviderAddresses:AllowedHosts).";
        }

        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return IPAddress.TryParse(host, out var address) ? Problem(address) : "The address is invalid.";
        }

        return !_allowLoopback && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            ? LoopbackProblem
            : null;
    }

    /// <summary>Why a connection to <paramref name="address"/> must not be made; null when it may.</summary>
    public string? Problem(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        address = Embedded(address);
        if (Loopback4.Contains(address) || address.Equals(IPAddress.IPv6Loopback))
        {
            return _allowLoopback ? null : LoopbackProblem;
        }

        if (Never.Any(n => n.Contains(address)))
        {
            return "The address is one no provider is at (link-local, cloud metadata, multicast or reserved).";
        }

        return !_allowPrivate && Private.Any(n => n.Contains(address))
            ? "The address is private, which this installation does not allow for providers (ProviderAddresses:AllowPrivate)."
            : null;
    }

    private const string LoopbackProblem = "The address is the machine the gateway runs on (ProviderAddresses:AllowLoopback).";

    /// <summary>An HTTP handler for provider calls: checks the host of every request and the address of every connection.</summary>
    public HttpMessageHandler Guard(SocketsHttpHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        handler.ConnectCallback = ConnectAsync;
        return new HostCheck(this, handler);
    }

    /// <summary>
    /// Connects to the first address of the host that is allowed and answers. Through an HTTP proxy the connection is to the
    /// proxy, which resolves the provider's name itself: then only the host is checked, and the proxy decides about the rest.
    /// </summary>
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endpoint = context.DnsEndPoint;
        var target = context.InitialRequestMessage.RequestUri;
        var proxied = target is null || endpoint.Port != target.Port || !string.Equals(endpoint.Host, target.IdnHost, StringComparison.OrdinalIgnoreCase);
        var addresses = IPAddress.TryParse(endpoint.Host, out var literal) ? [literal] : await _resolve(endpoint.Host, cancellationToken);

        string? problem = null;
        SocketException? failed = null;
        foreach (var address in addresses)
        {
            if (!proxied && Problem(address) is { } refused)
            {
                problem = refused;
                continue;
            }

            Socket? socket = null;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException ex)
            {
                socket?.Dispose();
                failed = ex;
            }
            catch
            {
                socket?.Dispose();
                throw;
            }
        }

        throw failed ?? (problem is null ? new SocketException((int)SocketError.HostNotFound) : new ProviderAddressException(problem) as Exception);
    }

    private bool IsListed(string host) =>
        host.Equals(GoogleTokenHost, StringComparison.OrdinalIgnoreCase) ||
        _hosts.Any(h => h.StartsWith("*.", StringComparison.Ordinal)
            ? host.Length > h.Length - 1 && host.EndsWith(h[1..], StringComparison.OrdinalIgnoreCase)
            : h == "*" || host.Equals(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>The IPv4 address an IPv6 address stands for (mapped, NAT64, 6to4), else the address itself.</summary>
    private static IPAddress Embedded(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6) { return address; }
        if (address.IsIPv4MappedToIPv6) { return address.MapToIPv4(); }
        var bytes = address.GetAddressBytes();
        if (SixToFour.Contains(address)) { return new IPAddress(bytes.AsSpan(2, 4)); }
        return Nat64.Contains(address) || (Compatible4.Contains(address) && !address.Equals(IPAddress.IPv6Loopback) && !address.Equals(IPAddress.IPv6Any))
            ? new IPAddress(bytes.AsSpan(12, 4))
            : address;
    }

    private sealed class HostCheck(ProviderAddressPolicy policy, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri is { } uri && policy.Problem(uri) is { } problem
                ? Task.FromException<HttpResponseMessage>(new HttpRequestException(problem, new ProviderAddressException(problem)))
                : base.SendAsync(request, cancellationToken);
    }
}

using System.Collections.Immutable;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Common;
using Fors.Domain.Networking;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Security;

/// <summary>
/// The admin user's address behind the reverse proxy. The connection comes from the proxy, so the gateway's trusted
/// proxies (Settings &gt; Trusted proxies) decide whether <c>X-Forwarded-For</c> is believed; they are read at most every
/// 30 seconds per instance. <c>Admin:AuditSourceAddress</c> decides how much of it is kept.
/// </summary>
public sealed partial class AdminClientAddresses(IServiceScopeFactory scopes, TimeProvider time, IOptions<AdminOptions> options,
    ILogger<AdminClientAddresses> logger)
{
    public const string ItemKey = "fors.clientAddress";
    private const string RateLimitItemKey = "fors.rateLimitAddress";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private ImmutableArray<IPNetwork> _trusted = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    /// <summary>Puts the formatted client address of <paramref name="http"/> in <c>Items[ItemKey]</c>, and the one for <see cref="RateLimitKey"/>.</summary>
    public async Task ResolveAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var client = await ClientAddressAsync(http);
        http.Items[RateLimitItemKey] = client;
        var mode = options.Value.AuditSourceAddress;
        if (mode != SourceAddressMode.None)
        {
            http.Items[ItemKey] = ClientAddresses.Format(client, mode);
        }
    }

    /// <summary>
    /// What requests without a signed-in user are counted by: the client's address (IPv6 by its /64, which one host has), so that a
    /// reverse proxy's users do not share one limit. Only in memory, whatever <see cref="AdminOptions.AuditSourceAddress"/> keeps.
    /// </summary>
    internal static string RateLimitKey(HttpContext http)
    {
        if ((http.Items[RateLimitItemKey] as IPAddress ?? http.Connection.RemoteIpAddress) is not { } address)
        {
            return "unknown";
        }

        address = NetworkRanges.Normalize(address);
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        bytes.AsSpan(8).Clear();
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>
    /// The client's address: <c>X-Forwarded-For</c> believed only from trusted proxies, as in the gateway. For a key's
    /// address allow-list (the Integration API), whatever <see cref="AdminOptions.AuditSourceAddress"/> keeps.
    /// </summary>
    public async Task<System.Net.IPAddress?> ClientAddressAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return ClientAddresses.Resolve(http.Connection.RemoteIpAddress, http.Request.Headers[ClientAddresses.ForwardedForHeader],
            (await TrustedAsync(http.RequestAborted)).AsSpan());
    }

    /// <summary>Forgets the cached list, after this instance saved new trusted proxies.</summary>
    public void Invalidate() => _readAt = DateTimeOffset.MinValue;

    private async ValueTask<ImmutableArray<IPNetwork>> TrustedAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (now - _readAt < CacheFor)
        {
            return _trusted;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            var settings = await db.Settings.AsNoTracking().Select(s => s.TrustedProxies).SingleOrDefaultAsync(ct);
            _trusted = [.. NetworkRanges.ParseValid(settings ?? [])];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Keep the last list; the connection address is used until the database answers.
            LogTrustedProxiesUnavailable(logger, ex.GetType().Name);
        }

        _readAt = now;
        return _trusted;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trusted proxies could not be read ({ExceptionType}); the last list read is used for admin client addresses")]
    private static partial void LogTrustedProxiesUnavailable(ILogger logger, string exceptionType);
}

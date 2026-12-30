using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using Fors.AdminApi.Security;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Integrations;

/// <summary>
/// Credential keys of active integrations, looked up by the key's HMAC (the gateway's pepper and hasher) and cached for
/// <see cref="CacheFor"/>; every key, team, department or integration change publishes <see cref="InvalidationKind.Keys"/>,
/// which empties the cache. While that cannot arrive (Redis is away), an entry is only used for
/// <see cref="WithoutRevocations"/>. Unknown keys are cached as misses too, so a client retrying with a wrong key costs no query.
/// </summary>
public sealed class IntegrationKeyStore : IDisposable
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan WithoutRevocations = TimeSpan.FromSeconds(5);

    private sealed record Entry(VirtualKey? Key, DateTimeOffset LoadedAt);

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 10_000 });
    private readonly IInvalidationBus _bus;
    private readonly TimeProvider _time;
    private readonly IServiceScopeFactory _scopes;
    private readonly IDisposable _subscription;

    /// <summary>Cancelled when the cache is emptied, so a key read before that and stored after it is not kept either.</summary>
    private CancellationTokenSource _generation = new();

    public IntegrationKeyStore(IServiceScopeFactory scopes, IInvalidationBus bus, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _scopes = scopes;
        _bus = bus;
        _time = time;
        _subscription = bus.Subscribe(kind =>
        {
            if (kind == InvalidationKind.Keys)
            {
                var old = Interlocked.Exchange(ref _generation, new CancellationTokenSource());
                old.Cancel();
                old.Dispose();
            }
        });
    }

    /// <summary>The key with <paramref name="hash"/>, its team, department and integration; null when there is none.</summary>
    public async Task<VirtualKey?> FindAsync(string hash, CancellationToken ct)
    {
        if (_cache.TryGetValue(hash, out Entry? cached) && cached is not null && (_time.GetUtcNow() - cached.LoadedAt < WithoutRevocations || _bus.IsConnected))
        {
            return cached.Key;
        }

        var asked = _time.GetUtcNow();
        var generation = CurrentGeneration();
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var key = await db.VirtualKeys.AsNoTracking().Include(k => k.Team!).ThenInclude(t => t.Department).Include(k => k.Integration)
            .FirstOrDefaultAsync(k => k.KeyHash == hash, ct);
        key?.IndexAllowLists();
        if (generation.IsCancellationRequested)
        {
            return key; // emptied meanwhile: the next request asks again
        }

        using var entry = _cache.CreateEntry(hash);
        entry.AddExpirationToken(new CancellationChangeToken(generation));
        entry.Value = new Entry(key, asked);
        entry.AbsoluteExpirationRelativeToNow = CacheFor;
        entry.Size = 1;
        return key;
    }

    private CancellationToken CurrentGeneration()
    {
        while (true)
        {
            try
            {
                return Volatile.Read(ref _generation).Token;
            }
            catch (ObjectDisposedException)
            {
                // Emptied between the read and the token: take the new one.
            }
        }
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _generation.Dispose();
        _cache.Dispose();
    }
}

/// <summary>
/// The Integration API's authentication (docs/integrations.md): <c>Authorization: Bearer fors-sk-…</c> with a credential
/// key of an active integration. The key's status, expiry, grace period, owner and client address list apply as on
/// the gateway; an assigned or ordinary key is refused. The principal carries the key's scopes, which the endpoints'
/// policies require, and its name is <c>integration:&lt;integration&gt;</c> for logs and security events.
/// </summary>
public sealed class IntegrationKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    VirtualKeyHasher hasher, IntegrationKeyStore keys, AdminClientAddresses addresses, TimeProvider time)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "IntegrationKey";
    public const string ScopeClaim = "fors:integration_scope";
    public const string IntegrationClaim = "fors:integration";
    public const string KeyClaim = "fors:key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var presented = header["Bearer ".Length..].Trim();
        if (!VirtualKeyHasher.LooksLikeKey(presented) || await keys.FindAsync(hasher.Hash(presented), Context.RequestAborted) is not { } key)
        {
            return AuthenticateResult.Fail("The key is missing or invalid.");
        }

        if (!key.IsUsable(time.GetUtcNow()) || key.Team is not { IsActive: true, Department.IsActive: true })
        {
            return AuthenticateResult.Fail("The key is revoked, expired or disabled, or its team or department is deactivated.");
        }

        if (key is not { IntegrationRole: IntegrationRole.Credential, Integration.IsActive: true })
        {
            return AuthenticateResult.Fail("Only a credential key of an active integration can use the Integration API.");
        }

        if (!key.IsAddressAllowed(await addresses.ClientAddressAsync(Context)))
        {
            return AuthenticateResult.Fail("The key may not be used from this address.");
        }

        Claim[] claims =
        [
            new(AdminClaims.Subject, $"integration-key:{key.Id}"),
            new(ClaimTypes.Name, $"integration:{key.Integration!.Name}"),
            new(IntegrationClaim, key.Integration!.Id.ToString()),
            new(KeyClaim, key.Id.ToString()),
            .. key.IntegrationScopes.Select(s => new Claim(ScopeClaim, s)),
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, ClaimTypes.Name, AdminClaims.Roles));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    /// <summary>The integration and credential key of the signed-in principal (from the claims above).</summary>
    public static (Guid IntegrationId, Guid KeyId) Caller(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return (Guid.Parse(user.FindFirst(IntegrationClaim)!.Value), Guid.Parse(user.FindFirst(KeyClaim)!.Value));
    }

    /// <summary>
    /// The policy of an endpoint any usable credential key of an active integration may read, without a scope: what the admin
    /// console shows to every visitor anyway (the branding).
    /// </summary>
    public const string AnyCredentialPolicy = "integration";

    /// <summary>The policy name for an endpoint that needs <paramref name="scope"/>.</summary>
    public static string Policy(string scope) => "integration:" + scope;

    /// <summary>One policy per known scope: this scheme only, the scope claim required; and <see cref="AnyCredentialPolicy"/>.</summary>
    public static void AddPolicies(Microsoft.AspNetCore.Authorization.AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddPolicy(AnyCredentialPolicy, p => p.AddAuthenticationSchemes(SchemeName).RequireAuthenticatedUser());
        foreach (var scope in IntegrationScopes.All)
        {
            options.AddPolicy(Policy(scope), p => p.AddAuthenticationSchemes(SchemeName).RequireAuthenticatedUser().RequireClaim(ScopeClaim, scope));
        }
    }
}

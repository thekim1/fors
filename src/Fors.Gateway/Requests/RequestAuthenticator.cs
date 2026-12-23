using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Authentication;
using Fors.Infrastructure.Security;

namespace Fors.Gateway.Requests;

/// <summary>
/// The key a request is made as, and the integration's credential key that made it as that key (<c>x-fors-on-behalf-of</c>,
/// docs/integrations.md); <see cref="Via"/> is null when the key was presented itself.
/// </summary>
internal readonly record struct AuthenticatedKey(VirtualKey Key, VirtualKey? Via);

/// <summary>Which key a request is made as. A request without a valid key is answered here and recorded, not accounted: it has no owner.</summary>
public sealed class RequestAuthenticator(
    KeyAuthenticator keys, AuthFailureThrottle authThrottle, AuthFailureRecorder authFailures, IOptionsMonitor<GatewayOptions> options, ILoggerFactory loggers)
{
    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);

    /// <summary>
    /// The presented key, checked; with <see cref="GatewayHeaders.OnBehalfOf"/> from a credential key, the assigned key it
    /// names, checked the same way. Null when refused (the answer has been written).
    /// </summary>
    internal async Task<AuthenticatedKey?> AuthenticateAsync(HttpContext http, GatewayEndpoint endpoint, DateTimeOffset now, CancellationToken ct)
    {
        var docs = options.CurrentValue.ErrorDocsUrl;
        var presented = KeyAuthenticator.ExtractKey(http.Request);
        var address = http.Connection.RemoteIpAddress;
        VirtualKey? key;
        if (authThrottle.IsLimited(address, out var retryAfter))
        {
            // Too many failed authentications from this address: no database lookups for it until the window ends.
            key = keys.FindCached(presented);
            if (key is null)
            {
                http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
                await GatewayErrors.WriteAsync(http, endpoint, GatewayError.TooManyAuthFailures(retryAfter), docs);
                return null;
            }
        }
        else
        {
            key = await keys.FindAsync(presented, ct);
        }

        if (key is null)
        {
            authThrottle.RecordFailure(address);
            authFailures.Record(string.IsNullOrEmpty(presented) ? AuthFailureReason.MissingKey : AuthFailureReason.InvalidKey,
                endpoint, null, http.Connection.RemoteIpAddress);
            http.Response.Headers.WWWAuthenticate = "Bearer";
            await GatewayErrors.WriteAsync(http, endpoint, GatewayError.InvalidApiKey, docs);
            return null;
        }

        var (error, reason) = key.GetStatus(now) switch
        {
            KeyStatus.Revoked => (GatewayError.KeyRevoked, AuthFailureReason.KeyRevoked),
            KeyStatus.Expired => (GatewayError.KeyExpired, AuthFailureReason.KeyExpired),
            KeyStatus.Disabled => (GatewayError.KeyDisabled, AuthFailureReason.KeyDisabled),
            _ when key.Team is not { IsActive: true } || key.Team.Department is not { IsActive: true }
                => (GatewayError.KeyOwnerInactive, AuthFailureReason.OwnerInactive),
            _ when key.IntegrationId is not null && key.Integration is not { IsActive: true }
                => (GatewayError.IntegrationInactive, AuthFailureReason.IntegrationInactive),
            _ when key.IntegrationRole == IntegrationRole.Assigned => (GatewayError.IntegrationOnly, AuthFailureReason.IntegrationOnly),
            _ => (null, default),
        };

        // After the status checks, so a revoked key is reported as revoked from wherever it is used.
        if (error is null && !key.IsAddressAllowed(http.Connection.RemoteIpAddress))
        {
            (error, reason) = (GatewayError.AddressNotAllowed, AuthFailureReason.AddressNotAllowed);
        }

        if (error is not null)
        {
            authFailures.Record(reason, endpoint, key, http.Connection.RemoteIpAddress);
            await GatewayErrors.WriteAsync(http, endpoint, error, docs);
            return null;
        }

        var onBehalfOf = http.Request.Headers[GatewayHeaders.OnBehalfOf];
        if (onBehalfOf.Count == 0)
        {
            return new AuthenticatedKey(key, null);
        }

        var acting = ActAs(http, endpoint, key, onBehalfOf, now);
        if (acting.Error is { } refusal)
        {
            await GatewayErrors.WriteAsync(http, endpoint, refusal, docs);
            return null;
        }

        // Echoed, so the caller can check that the gateway applied it (an older instance ignores the header).
        http.Response.Headers[GatewayHeaders.OnBehalfOf] = acting.Key!.Id.ToString();
        return new AuthenticatedKey(acting.Key, key);
    }

    /// <summary>
    /// The assigned key named in <c>x-fors-on-behalf-of</c> (docs/integrations.md): only a credential key may send it, and
    /// only for a key of its own integration, which it already carries from the key cache, so this is a lookup. The named
    /// key's status and owner are checked as if it had been presented; the client address and the credential key's own
    /// status were checked already. Its residencies were narrowed to the credential key's when it was loaded
    /// (<see cref="VirtualKey.BoundBy"/>); a key with none left is refused. Refusals are security event 1006, not authentication failures: the caller did
    /// authenticate.
    /// </summary>
    private (VirtualKey? Key, GatewayError? Error) ActAs(HttpContext http, GatewayEndpoint endpoint, VirtualKey caller, StringValues value, DateTimeOffset now)
    {
        if (value.Count != 1 || !Guid.TryParseExact(value[0].AsSpan().Trim(), "D", out var id))
        {
            return (null, GatewayError.InvalidOnBehalfOf);
        }

        var assigned = caller.IntegrationRole == IntegrationRole.Credential ? caller.AssignedKey(id) : null;
        // A refusal of the assigned key is 403: the caller authenticated, so a 401 would wrongly say its own key failed.
        var (error, reason) = assigned is null
            ? caller.IntegrationRole != IntegrationRole.Credential
                ? (GatewayError.NotCredentialKey, "not_credential")
                : caller.IsRevokedAssignedKey(id)
                    ? (GatewayError.ActingKeyRevoked, "key_revoked")
                    : (GatewayError.KeyNotAssigned, "key_not_assigned")
            : assigned.GetStatus(now) switch
            {
                KeyStatus.Revoked => (GatewayError.ActingKeyRevoked, "key_revoked"),
                KeyStatus.Expired => (GatewayError.ActingKeyExpired, "key_expired"),
                KeyStatus.Disabled => (GatewayError.KeyDisabled, "key_disabled"),
                _ when assigned.Team is not { IsActive: true } || assigned.Team.Department is not { IsActive: true }
                    => (GatewayError.KeyOwnerInactive, "owner_inactive"),
                _ when assigned.NoCommonResidency => (GatewayError.NoCommonResidency, "no_common_residency"),
                _ => ((GatewayError?)null, (string?)null),
            };
        if (error is null)
        {
            return (assigned, null);
        }

        if (_security.IsEnabled(LogLevel.Warning))
        {
            SecurityEvents.DelegationRefused(_security, reason!, RequestIdMiddleware.Get(http), SecurityEvents.Printable(RequestHeaders.Shorten(value.ToString())),
                endpoint.ToString(), caller.Id, caller.Prefix, caller.TeamId, caller.Team?.DepartmentId ?? Guid.Empty);
        }

        return (null, error);
    }
}

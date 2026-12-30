using Microsoft.Extensions.Options;
using Fors.AdminApi.Common;

namespace Fors.AdminApi.Security;

public static class AdminRateLimiting
{
    /// <summary>
    /// <see cref="AdminPolicies.PerUserRateLimit"/>: <see cref="AdminOptions.RequestsPerMinute"/> per signed-in user, or per
    /// client address (behind the trusted proxies) without one, which only the setup pages allow, in fixed one-minute windows without a queue.
    /// </summary>
    public static IServiceCollection AddAdminRateLimiting(this IServiceCollection services) => services.AddRateLimiter(o => o
        .AddPerMinutePolicy(AdminPolicies.PerUserRateLimit,
            http => http.User.FindFirst(AdminClaims.Subject)?.Value ?? AdminClientAddresses.RateLimitKey(http),
            http => http.RequestServices.GetRequiredService<IOptions<AdminOptions>>().Value.RequestsPerMinute)
        .AddPerMinutePolicy(AdminPolicies.PerIntegrationKeyRateLimit,
            http => http.User.FindFirst(Integrations.IntegrationKeyHandler.KeyClaim)?.Value ?? AdminClientAddresses.RateLimitKey(http),
            http => http.RequestServices.GetRequiredService<IOptions<AdminOptions>>().Value.IntegrationRequestsPerMinute)
        .RejectWithProblem("Too many requests. Wait a minute."));
}

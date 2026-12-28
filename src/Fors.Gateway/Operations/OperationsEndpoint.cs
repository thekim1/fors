using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Fors.Gateway.Budgets;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Security;

namespace Fors.Gateway.Operations;

public static class OperationsEndpoint
{
    /// <summary>
    /// <see cref="OperationsSignature.Path"/>: health, version and usage writer state for the admin API's operations page,
    /// signed with the key pepper (<see cref="OperationsSignature"/>). Not in the OpenAPI document.
    /// </summary>
    public static void MapGatewayOperations(this IEndpointRouteBuilder app)
    {
        app.MapGet(OperationsSignature.Path, async (HttpContext http, IOptions<GatewaySecurityOptions> security,
            TimeProvider time, UsageWriter writer, AlertNotifier alerts, HealthCheckService health, CancellationToken ct) =>
        {
            if (!IsSigned(http, security.Value, time, OperationsSignature.Path))
            {
                return Results.Unauthorized();
            }
            http.Response.Headers.CacheControl = "no-store";
            var report = await health.CheckHealthAsync(ct);
            var status = writer.Status;
            return Results.Ok(new GatewayOperationsStatus(
                status.ConsecutiveFailures > 0 && report.Status == HealthStatus.Healthy ? "Degraded" : report.Status.ToString(),
                typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "unknown", status, alerts.Status));
        }).ExcludeFromDescription();
        app.MapPost(OperationsSignature.AlertTestPath, async (HttpContext http, IOptions<GatewaySecurityOptions> security, TimeProvider time, AlertNotifier alerts) =>
        {
            if (!IsSigned(http, security.Value, time, OperationsSignature.AlertTestPath))
            {
                return Results.Unauthorized();
            }

            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await alerts.SendTestAsync());
        }).ExcludeFromDescription();
    }

    private static bool IsSigned(HttpContext http, GatewaySecurityOptions security, TimeProvider time, string path) =>
        OperationsSignature.Verify(security.KeyPepper, http.Request.Headers[OperationsSignature.TimestampHeader].ToString(),
            http.Request.Headers[OperationsSignature.SignatureHeader].ToString(), time.GetUtcNow(), http.Request.Method, path);
}

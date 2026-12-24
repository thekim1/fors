using Microsoft.Extensions.Diagnostics.HealthChecks;
using Fors.Gateway.Routing;
using Fors.Infrastructure.Persistence;

namespace Fors.Gateway.Operations;

/// <summary>
/// The database's part of <c>/health/ready</c>. A gateway that has its configuration in memory keeps answering keys it knows while Postgres
/// is away (<see cref="GatewayOptions.KeyStaleMinutes"/>), so it is degraded, which is still ready: "not ready" would make a load balancer take
/// every instance out of service. Before the first load it can answer nothing, and is not ready.
/// </summary>
internal sealed class DatabaseReadiness(IHealthCheck database, GatewayCatalog catalog) : IHealthCheck
{
    /// <summary>Shorter than the probes' own timeouts (5 s in the Kubernetes manifests), which would count as not ready.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        var healthy = false;
        try
        {
            healthy = (await database.CheckHealthAsync(context, limit.Token).WaitAsync(limit.Token)).Status == HealthStatus.Healthy;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Not reachable in time.
        }

        return healthy ? HealthCheckResult.Healthy()
            : catalog.HasLoaded ? HealthCheckResult.Degraded("The database cannot be reached; known keys still work.")
            : HealthCheckResult.Unhealthy("The database cannot be reached.");
    }

    public static void Use(HealthCheckServiceOptions options)
    {
        foreach (var registration in options.Registrations.Where(r => r.Name == nameof(GatewayDbContext)))
        {
            var database = registration.Factory;
            registration.Factory = services => new DatabaseReadiness(database(services), services.GetRequiredService<GatewayCatalog>());
        }
    }
}

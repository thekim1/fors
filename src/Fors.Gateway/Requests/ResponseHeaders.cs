using System.Globalization;
using Fors.Domain.Entities;

namespace Fors.Gateway.Requests;

/// <summary>Writes the gateway's own response headers (<see cref="GatewayHeaders"/>).</summary>
internal static class ResponseHeaders
{
    internal static void SetRouting(HttpContext http, ModelDeployment deployment, int fallbacks)
    {
        http.Response.Headers[GatewayHeaders.Provider] = deployment.ProviderAccount!.Name;
        http.Response.Headers[GatewayHeaders.Model] = deployment.Name;
        http.Response.Headers[GatewayHeaders.Residency] = deployment.ProviderAccount.Residency.ToString();
        http.Response.Headers[GatewayHeaders.Fallbacks] = fallbacks.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The remaining budget in USD.</summary>
    internal static void SetBudgetRemaining(HttpContext http, decimal remainingUsd) =>
        http.Response.Headers[GatewayHeaders.BudgetRemainingUsd] = remainingUsd.ToString("0.00", CultureInfo.InvariantCulture);
}

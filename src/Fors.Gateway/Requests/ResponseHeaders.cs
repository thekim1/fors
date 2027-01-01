using System.Buffers;
using System.Collections.ObjectModel;
using System.Globalization;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Requests;

/// <summary>Writes the gateway's own response headers (<see cref="GatewayHeaders"/>) and those it passes on from a provider.</summary>
internal static class ResponseHeaders
{
    private const int MaxIgnored = 20;
    private const int MaxParameterName = 64;

    /// <summary>What a parameter's name consists of. A client may send any other name, and not everything can stand in a header.</summary>
    private static readonly SearchValues<char> NameCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-.");

    internal static void SetRouting(HttpContext http, ModelDeployment deployment, int fallbacks)
    {
        http.Response.Headers[GatewayHeaders.Provider] = deployment.ProviderAccount!.Name;
        http.Response.Headers[GatewayHeaders.Model] = deployment.Name;
        http.Response.Headers[GatewayHeaders.Residency] = deployment.ProviderAccount.Residency.ToString();
        http.Response.Headers[GatewayHeaders.Fallbacks] = fallbacks.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The <paramref name="parameters"/> that the model did not get because it does not have them.</summary>
    internal static void SetIgnored(HttpContext http, HashSet<string> parameters)
    {
        if (parameters.Count == 0)
        {
            return;
        }

        var names = parameters.Where(name => name.Length is > 0 and <= MaxParameterName && !name.AsSpan().ContainsAnyExcept(NameCharacters)).Order(StringComparer.Ordinal).Take(MaxIgnored);
        if (string.Join(", ", names) is { Length: > 0 } value)
        {
            http.Response.Headers[GatewayHeaders.Ignored] = value;
        }
    }

    /// <summary>The headers of the provider's answer that the client gets.</summary>
    internal static void SetPassedOn(HttpContext http, ProviderResult answer)
    {
        foreach (var (name, value) in answer.ResponseHeaders ?? ReadOnlyDictionary<string, string>.Empty)
        {
            http.Response.Headers[name] = value;
        }
    }

    /// <summary>The remaining budget in USD.</summary>
    internal static void SetBudgetRemaining(HttpContext http, decimal remainingUsd) =>
        http.Response.Headers[GatewayHeaders.BudgetRemainingUsd] = remainingUsd.ToString("0.00", CultureInfo.InvariantCulture);
}

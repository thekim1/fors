using Microsoft.Extensions.Primitives;
using Fors.Domain;
using Fors.Domain.Routing;
using Fors.Infrastructure.Security;

namespace Fors.Gateway.Requests;

/// <summary>Reads the gateway's own request headers (<see cref="GatewayHeaders"/>).</summary>
internal static class RequestHeaders
{
    /// <summary>
    /// The client's run id and step (<see cref="GatewayHeaders.RunId"/>, <see cref="GatewayHeaders.Step"/>), stored on the
    /// usage record: opaque, trimmed, at most 100 characters kept, control characters replaced. Never refused, since
    /// metadata must not fail a model call; absent headers cost a lookup each and allocate nothing.
    /// </summary>
    internal static (string? RunId, string? Step) ReadRunMetadata(HttpRequest request) =>
        (Metadata(request.Headers[GatewayHeaders.RunId]), Metadata(request.Headers[GatewayHeaders.Step]));

    private static string? Metadata(StringValues values)
    {
        if (values.Count == 0 || values[0] is not { } first)
        {
            return null;
        }

        var trimmed = first.Trim();
        return trimmed.Length == 0 ? null : SecurityEvents.Printable(Shorten(trimmed));
    }

    /// <summary>
    /// The request's residency ceiling (<see cref="GatewayHeaders.MaxResidency"/>). Null when it is absent and
    /// the key does not require it, or when it is valid; otherwise the 400 to answer with. Two values (a repeated header or
    /// a list) are refused: a ceiling that is not understood must not be ignored. Allocates nothing.
    /// </summary>
    internal static GatewayError? ReadMaxResidency(HttpRequest request, AuthenticatedKey key, out DataResidency? ceiling)
    {
        ceiling = null;
        var values = request.Headers[GatewayHeaders.MaxResidency];
        if (values.Count == 0)
        {
            // Required when either key requires it: a platform's credential key keeps its rule for every key it acts as.
            return key.Key.RequireMaxResidency || key.Via?.RequireMaxResidency == true ? GatewayError.MaxResidencyMissing : null;
        }

        if (values.Count > 1 || !ResidencyCeiling.TryParse(values[0], out var parsed))
        {
            return GatewayError.InvalidMaxResidency;
        }

        ceiling = parsed;
        return null;
    }

    internal static string Shorten(string value) => value.Length > 100 ? value[..100] : value;
}

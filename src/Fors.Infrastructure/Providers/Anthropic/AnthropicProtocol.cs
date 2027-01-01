using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// What a client of the Messages API asked for outside the body, already limited to what may be sent on: the API version, the betas as one
/// <c>anthropic-beta</c> value, and whether it called the beta API (<c>?beta=true</c>). <paramref name="LeftOut"/> names the rest.
/// </summary>
public sealed record AnthropicRequestOptions(string? Version, string? Betas, bool BetaApi, IReadOnlyCollection<string> LeftOut);

/// <summary>The headers of Anthropic's API that pass through the gateway, by name: nothing else of a request's or an answer's headers does.</summary>
public static class AnthropicProtocol
{
    public const string BetaHeader = "anthropic-beta";
    public const string ShouldRetryHeader = "x-should-retry";
    public const string RetryAfterHeader = "retry-after";
    private const string RateLimitPrefix = "anthropic-ratelimit-";

    /// <summary>The first version without <c>temperature</c>, <c>top_p</c> and <c>top_k</c>, which it answers with 400.</summary>
    public const string VersionWithoutSampling = "2026-10-21";

    /// <summary>The versions whose answers the gateway can read the usage of. (2023-01-01 streams in another format.)</summary>
    public static FrozenSet<string> Versions { get; } = FrozenSet.Create(StringComparer.Ordinal, AnthropicAdapter.ApiVersion, VersionWithoutSampling);

    private const int MaxHeaderValue = 256;
    private const int MaxHeaders = 40;
    private static readonly SearchValues<char> NameCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-");

    /// <summary>
    /// The headers of an answer that the client gets: the provider's rate limits, and whether and when to try again. Those that identify the
    /// account (<c>anthropic-organization-id</c>, <c>anthropic-workspace-id</c>) or set cookies are not among them. Null when there are none.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? ResponseHeaders(HttpResponseMessage response, TimeSpan? retryAfter)
    {
        ArgumentNullException.ThrowIfNull(response);
        Dictionary<string, string>? headers = null;
        foreach (var (name, values) in response.Headers.NonValidated)
        {
            if (name.StartsWith(RateLimitPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = values.ToString();
                if (value.Length is > 0 and <= MaxHeaderValue && name.Length <= MaxHeaderValue && !name.AsSpan().ContainsAnyExcept(NameCharacters)
                    && !value.AsSpan().ContainsAnyExceptInRange(' ', '~') && (headers?.Count ?? 0) < MaxHeaders)
                {
                    (headers ??= [])[name.ToLowerInvariant()] = value;
                }
            }
            else if (name.Equals(ShouldRetryHeader, StringComparison.OrdinalIgnoreCase) && bool.TryParse(values.ToString(), out var retry))
            {
                (headers ??= [])[ShouldRetryHeader] = ShouldRetry(retry);
            }
        }

        if (retryAfter is { } wait)
        {
            (headers ??= [])[RetryAfterHeader] = WholeSeconds(wait);
        }

        return headers;
    }

    public static string ShouldRetry(bool retry) => retry ? "true" : "false";

    /// <summary><paramref name="wait"/> as a <c>Retry-After</c> value: rounded up, since a client that comes back too early is refused again.</summary>
    public static string WholeSeconds(TimeSpan wait) => ((long)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
}

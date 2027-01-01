using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Reflection;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers.Amazon;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.Google;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// How a provider expects to be authenticated, in one place for every way the gateway talks to providers (HTTP calls,
/// realtime WebSockets, model discovery). Credentials are only ever put in headers, never in URLs.
/// </summary>
public static class ProviderAuth
{
    public const string AnthropicVersionHeader = "anthropic-version";

    /// <summary>
    /// Calls <paramref name="set"/> with each header the provider needs: the credential in the header its
    /// <see cref="ProviderAuthMode"/> names, and Anthropic's API version. <paramref name="state"/> keeps the callback static.
    /// </summary>
    public static void Apply<TState>(ProviderAccount provider, string? credential, TState state, Action<TState, string, string> set)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(set);
        if (!string.IsNullOrEmpty(credential))
        {
            switch (provider.AuthMode)
            {
                case ProviderAuthMode.Bearer:
                    set(state, "Authorization", "Bearer " + credential);
                    break;
                case ProviderAuthMode.ApiKeyHeader:
                    set(state, "api-key", credential);
                    break;
                case ProviderAuthMode.XApiKeyHeader:
                    set(state, "x-api-key", credential);
                    break;
            }
        }

        if (provider.Type == ProviderType.Anthropic)
        {
            set(state, AnthropicVersionHeader, AnthropicAdapter.ApiVersion);
        }
    }

    public static void Apply(HttpRequestMessage request, ProviderAccount provider, string? credential)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.Type == ProviderType.Gemini && !string.IsNullOrEmpty(credential) && request.RequestUri is { } address && GeminiEndpoint.TakesApiKeyHeader(address))
        {
            request.Headers.TryAddWithoutValidation(GeminiEndpoint.ApiKeyHeader, credential);
            return;
        }

        if (provider.AuthMode == ProviderAuthMode.Bearer && !string.IsNullOrEmpty(credential))
        {
            // The typed header: no "Bearer " string to build and parse again.
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
            credential = null;
        }

        Apply(provider, credential, request.Headers, static (headers, name, value) =>
        {
            if (!headers.Contains(name)) // the client may have chosen the API version
            {
                headers.TryAddWithoutValidation(name, value);
            }
        });
    }

    /// <summary>
    /// As <see cref="Apply(HttpRequestMessage, ProviderAccount, string?)"/> for every way to authenticate: also signs a request to AWS, body
    /// included, and gets the access token of a Google service account. Call it when the request is otherwise ready to be sent.
    /// </summary>
    /// <returns>Null when the request can be sent, else why it cannot.</returns>
    public static ValueTask<ProviderFailure?> ApplyAsync(HttpRequestMessage request, ProviderAccount provider, string? credential, ProviderHttpClient http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        return ApplyAsync(request, provider, credential, http.GoogleTokens, http.Time, cancellationToken);
    }

    /// <summary>The same for a caller with an HTTP client of its own (model discovery).</summary>
    public static ValueTask<ProviderFailure?> ApplyAsync(
        HttpRequestMessage request, ProviderAccount provider, string? credential, GoogleAccessTokens googleTokens, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        switch (provider.AuthMode)
        {
            case ProviderAuthMode.AwsAccessKey:
                return SignAsync(request, provider, credential, time, cancellationToken);
            case ProviderAuthMode.GoogleServiceAccount:
                return AddGoogleTokenAsync(request, credential, googleTokens, cancellationToken);
            default:
                Apply(request, provider, credential);
                return default;
        }
    }

    private static async ValueTask<ProviderFailure?> SignAsync(HttpRequestMessage request, ProviderAccount provider, string? credential, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(time);
        if (!AwsAccessKey.TryParse(credential, out var key))
        {
            return ProviderFailure.CredentialInvalid;
        }

        if (BedrockEndpoint.Region(provider.BaseUrl) is not { } region)
        {
            return new ProviderFailure(500, ProviderFailureCause.Misconfigured, "aws_region_unknown");
        }

        Apply(request, provider, credential); // the headers that are not a credential
        var body = request.Content switch
        {
            null => default,
            PooledJsonContent json => json.Written,
            var other => await other.ReadAsByteArrayAsync(cancellationToken),
        };
        AwsSignature.Sign(request, body.Span, key, region, time.GetUtcNow(), BedrockEndpoint.IsMantle(provider.BaseUrl) ? AwsSignature.MantleService : AwsSignature.BedrockService);
        return null;
    }

    private static async ValueTask<ProviderFailure?> AddGoogleTokenAsync(HttpRequestMessage request, string? credential, GoogleAccessTokens googleTokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(googleTokens);
        var (token, failure) = await googleTokens.GetAsync(credential, cancellationToken);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return failure;
    }

    public static void Apply(ClientWebSocketOptions options, ProviderAccount provider, string? credential)
    {
        ArgumentNullException.ThrowIfNull(options);
        Apply(provider, credential, options, static (o, name, value) => o.SetRequestHeader(name, value));
    }
}

/// <summary>Transport rules shared by the HTTP adapters and the realtime connector.</summary>
public static class ProviderTransport
{
    /// <summary>Upper bound of a provider's <see cref="ProviderAccount.TimeoutSeconds"/> for an HTTP call (headers, or the whole JSON answer).</summary>
    public const int MaxRequestTimeoutSeconds = 900;

    /// <summary>Upper bound for opening a realtime WebSocket: a handshake that takes longer is not going to work.</summary>
    public const int MaxRealtimeConnectTimeoutSeconds = 120;

    /// <summary><c>Fors-LlmGateway/{version}</c>: the assembly's informational version, without build metadata.</summary>
    public static ProductInfoHeaderValue UserAgent { get; } = new("Fors-LlmGateway", InformationalVersion());

    public static TimeSpan RequestTimeout(ProviderAccount provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return TimeSpan.FromSeconds(Math.Clamp(provider.TimeoutSeconds, 1, MaxRequestTimeoutSeconds));
    }

    public static TimeSpan RealtimeConnectTimeout(ProviderAccount provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return TimeSpan.FromSeconds(Math.Clamp(provider.TimeoutSeconds, 1, MaxRealtimeConnectTimeoutSeconds));
    }

    /// <summary>Whether <paramref name="uri"/> may be used: with <paramref name="requireHttps"/> (production) only <c>https</c> and <c>wss</c>.</summary>
    public static bool IsPermitted(Uri uri, bool requireHttps)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return !requireHttps || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeWss;
    }

    /// <summary>
    /// <paramref name="path"/> appended to the base URL's path. A query string on the base URL (e.g. Azure's
    /// <c>api-version</c>) is kept after it, and <paramref name="extraQuery"/> follows.
    /// </summary>
    public static Uri BuildUri(string baseUrl, string path, string? extraQuery = null)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        var query = baseUrl.IndexOf('?', StringComparison.Ordinal);
        var address = query < 0
            ? baseUrl.TrimEnd('/') + "/" + path
            : baseUrl[..query].TrimEnd('/') + "/" + path + baseUrl[query..];
        return new Uri(extraQuery is null ? address : address + (query < 0 ? "?" : "&") + extraQuery);
    }

    /// <summary>
    /// How long an error response asks the client to wait: <c>retry-after-ms</c> (OpenAI, Azure OpenAI) or
    /// <c>Retry-After</c> in seconds or as an HTTP date. Null when neither is present or the delay is not positive.
    /// </summary>
    public static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.Headers.TryGetValues("retry-after-ms", out var values)
            && double.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms)
            && ms > 0 && ms < TimeSpan.MaxValue.TotalMilliseconds)
        {
            return TimeSpan.FromMilliseconds(ms);
        }

        var delay = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - (response.Headers.Date ?? now),
            _ => (TimeSpan?)null,
        };
        return delay > TimeSpan.Zero ? delay : null;
    }

    /// <summary>The provider path of <paramref name="endpoint"/> (see <see cref="GatewayEndpoints"/>).</summary>
    public static string UpstreamPath(GatewayEndpoint endpoint) =>
        GatewayEndpoints.Info(endpoint).UpstreamPath ?? throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, "The endpoint is never sent to a provider.");

    private static string InformationalVersion()
    {
        var version = typeof(ProviderTransport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(ProviderTransport).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        var metadata = version.IndexOf('+', StringComparison.Ordinal);
        return metadata < 0 ? version : version[..metadata];
    }
}

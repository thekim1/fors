using Fors.Domain;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>Anthropic's own Messages API, or a server that speaks it.</summary>
public sealed class AnthropicAdapter(ProviderHttpClient http, TimeProvider time) : ClaudeAdapterBase(http, time)
{
    /// <summary>Sent as <c>anthropic-version</c> by <see cref="ProviderAuth"/> unless the client asked for another of <see cref="AnthropicProtocol.Versions"/>.</summary>
    public const string ApiVersion = "2023-06-01";

    public override bool CanHandle(ProviderType type) => type == ProviderType.Anthropic;

    public override Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        call.Ignored?.UnionWith(call.Anthropic?.LeftOut ?? []);
        return call.Endpoint switch
        {
            GatewayEndpoint.ChatCompletions or GatewayEndpoint.AnthropicMessages =>
                SendMessagesAsync(call, Address(GatewayEndpoint.AnthropicMessages), ClaudePlatform.Anthropic, cancellationToken),
            GatewayEndpoint.AnthropicCountTokens => CountTokensAsync(call, Address(call.Endpoint), new PooledJsonContent(call.Body), cancellationToken),
            _ => Task.FromResult<ProviderResult>(ProviderFailure.EndpointNotSupported),
        };

        Uri Address(GatewayEndpoint endpoint) =>
            ProviderTransport.BuildUri(call.Provider.BaseUrl, ProviderTransport.UpstreamPath(endpoint), call.Anthropic?.BetaApi == true ? "beta=true" : null);
    }

    protected override void AddHeaders(HttpRequestMessage request, ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(call);
        if (call.Anthropic?.Version is { } version)
        {
            request.Headers.TryAddWithoutValidation(ProviderAuth.AnthropicVersionHeader, version);
        }

        if (call.Anthropic?.Betas is { } betas)
        {
            request.Headers.TryAddWithoutValidation(AnthropicProtocol.BetaHeader, betas);
        }
    }
}

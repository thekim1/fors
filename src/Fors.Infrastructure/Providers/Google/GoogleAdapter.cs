using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// Google's two platforms. The Gemini API is called through its OpenAI-compatible endpoint, and for embeddings in Google's own format
/// (<see cref="GeminiEmbeddings"/>). On Vertex AI the model decides
/// (<see cref="VertexEndpoint"/>): Gemini and open models through the OpenAI-compatible endpoint, Claude in Anthropic's own format, and
/// embeddings in Google's.
/// </summary>
public sealed class GoogleAdapter(ProviderHttpClient http, TimeProvider time) : ClaudeAdapterBase(http, time)
{
    private readonly OpenAIRoute _openAI = new(http);

    public override bool CanHandle(ProviderType type) => type is ProviderType.Gemini or ProviderType.VertexAI;

    public override Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Provider.Type == ProviderType.Gemini)
        {
            if (call.Endpoint == GatewayEndpoint.Embeddings && GeminiEndpoint.EmbeddingsUrl(call.Provider.BaseUrl, Id(call)) is { } address)
            {
                return EmbedAsync(call, new Uri(address), request => GeminiEmbeddings.Batches(request, Id(call)), GeminiEmbeddings.Read, cancellationToken);
            }

            return call.Endpoint is GatewayEndpoint.ChatCompletions or GatewayEndpoint.Embeddings or GatewayEndpoint.ImageGenerations
                ? _openAI.SendAsync(call, cancellationToken)
                : NotSupported;
        }

        if (VertexEndpoint.IsClaude(call.Deployment))
        {
            return call.Endpoint switch
            {
                GatewayEndpoint.ChatCompletions or GatewayEndpoint.AnthropicMessages =>
                    SendMessagesAsync(call, Model(call, "anthropic", $"{Id(call)}:{(call.Stream ? "streamRawPredict" : "rawPredict")}"), ClaudePlatform.VertexAI, cancellationToken),

                // Not the model's own address: which model it is stands in the body.
                GatewayEndpoint.AnthropicCountTokens =>
                    CountTokensAsync(call, Model(call, "anthropic", "count-tokens:rawPredict"),
                        new PooledJsonContent(call.Body, FrozenSet<string>.Empty, new JsonObject { ["anthropic_version"] = ClaudePlatform.VertexAI.Version, ["model"] = Id(call) }), cancellationToken),
                _ => NotSupported,
            };
        }

        return call.Endpoint switch
        {
            GatewayEndpoint.ChatCompletions => _openAI.SendAsync(call, cancellationToken),
            GatewayEndpoint.Embeddings =>
                EmbedAsync(call, Model(call, "google", VertexEmbeddings.Address(Id(call))), request => VertexEmbeddings.Batches(request, Id(call)), VertexEmbeddings.Read, cancellationToken),
            _ => NotSupported,
        };
    }

    private static Task<ProviderResult> NotSupported => Task.FromResult<ProviderResult>(ProviderFailure.EndpointNotSupported);

    private static string Id(ProviderCall call) => VertexEndpoint.ModelId(call.Deployment.UpstreamModel);

    /// <summary><c>…/publishers/{publisher}/models/{model}:{method}</c>. A version is written with an at sign, as Google does.</summary>
    private static Uri Model(ProviderCall call, string publisher, string modelAndMethod) =>
        ProviderTransport.BuildUri(call.Provider.BaseUrl, $"publishers/{publisher}/models/{Uri.EscapeDataString(modelAndMethod).Replace("%40", "@", StringComparison.Ordinal).Replace("%3A", ":", StringComparison.Ordinal)}");

    /// <summary>The OpenAI-compatible endpoints of both platforms.</summary>
    private sealed class OpenAIRoute(ProviderHttpClient http) : OpenAICompatibleAdapter(http)
    {
        protected override Uri Address(ProviderCall call, GatewayEndpoint endpoint) => call.Provider.Type == ProviderType.VertexAI
            ? ProviderTransport.BuildUri(call.Provider.BaseUrl, "endpoints/openapi/" + ProviderTransport.UpstreamPath(endpoint))
            : base.Address(call, endpoint);

        protected override HttpContent Content(ProviderCall call, JsonObject body)
        {
            var vertex = call.Provider.Type == ProviderType.VertexAI;
            switch (call.Endpoint)
            {
                // Open models on Vertex AI have the parameters of the server they run on.
                case GatewayEndpoint.ChatCompletions when vertex && !VertexEndpoint.PublisherModel(call.Deployment.UpstreamModel).StartsWith("google/", StringComparison.OrdinalIgnoreCase):
                    GoogleChatRequest.CheckNames(body);
                    GoogleChatRequest.CheckMessages(body);
                    return base.Content(call, body);
                case GatewayEndpoint.ChatCompletions:
                    return GoogleChatRequest.Content(body, call.Deployment, vertex, call.Ignored);
                case GatewayEndpoint.Embeddings:
                    return GoogleChatRequest.Embeddings(body, call.PolicyParameters, call.Ignored);
                case GatewayEndpoint.ImageGenerations:
                    return GoogleChatRequest.Images(body, call.PolicyParameters, call.Ignored);
                default:
                    return base.Content(call, body);
            }
        }

        /// <summary>An error in the middle of a stream comes in an array, which no OpenAI client reads.</summary>
        protected override IEnumerable<SseEvent>? Transform(SseEvent evt, UsageAccumulator usage, bool clientWantsUsage)
        {
            if (evt.Utf8.Span is not [(byte)'[', ..] || evt.IsDone)
            {
                return base.Transform(evt, usage, clientWantsUsage);
            }

            try
            {
                return JsonNode.Parse(evt.Utf8.Span) is JsonArray { Count: > 0 } events && events[0] is { } first ? [new SseEvent(null, first.ToJsonString())] : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}

using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// Amazon Bedrock's runtime endpoint. The model decides which of its APIs is called (<see cref="BedrockEndpoint.Api"/>): Claude through InvokeModel in
/// Anthropic's own format, OpenAI's and xAI's models through the OpenAI-compatible API, every other chat model through Converse, and embeddings in the
/// publisher's format.
/// </summary>
public sealed class BedrockAdapter(ProviderHttpClient http, TimeProvider time) : ClaudeAdapterBase(http, time)
{
    private readonly TimeProvider _time = time;
    private readonly OpenAIRoute _openAI = new(http);

    public override bool CanHandle(ProviderType type) => type == ProviderType.AmazonBedrock;

    public override Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        return (BedrockEndpoint.Api(call.Deployment), call.Endpoint) switch
        {
            (BedrockApi.Claude, GatewayEndpoint.ChatCompletions or GatewayEndpoint.AnthropicMessages) =>
                SendMessagesAsync(call, ModelAddress(call, call.Stream ? "invoke-with-response-stream" : "invoke"), ClaudePlatform.AmazonBedrock, cancellationToken),
            (BedrockApi.Claude, GatewayEndpoint.AnthropicCountTokens) => CountClaudeTokensAsync(call, cancellationToken),
            (BedrockApi.OpenAI, GatewayEndpoint.ChatCompletions or GatewayEndpoint.Responses) => _openAI.SendAsync(call, cancellationToken),
            (BedrockApi.Converse, GatewayEndpoint.ChatCompletions) => ConverseAsync(call, cancellationToken),
            (BedrockApi.Embeddings, GatewayEndpoint.Embeddings) =>
                EmbedAsync(call, ModelAddress(call, "invoke"), request => BedrockEmbeddings.Batches(request, BedrockEndpoint.ModelId(call.Deployment)), BedrockEmbeddings.Read, cancellationToken),
            _ => Task.FromResult<ProviderResult>(ProviderFailure.EndpointNotSupported),
        };
    }

    /// <summary>
    /// <c>/model/{id}/{action}</c>. The id is one path segment: a version's colon and an ARN's slash are escaped.
    /// </summary>
    internal static Uri ModelAddress(ProviderCall call, string action, string? modelId = null) =>
        ProviderTransport.BuildUri(call.Provider.BaseUrl, $"model/{Uri.EscapeDataString(modelId ?? call.Deployment.UpstreamModel)}/{action}");

    /// <summary>
    /// Token counting, which AWS has in two places: at the runtime endpoint for Claude up to 4.6, and in Anthropic's own format at
    /// <c>bedrock-mantle</c> for newer models. Both want the model itself, not an inference profile.
    /// </summary>
    private async Task<ProviderResult> CountClaudeTokensAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        var model = BedrockEndpoint.ModelId(call.Deployment);
        if (BedrockEndpoint.CountsTokens(call.Deployment))
        {
            // The request as InvokeModel would get it, in base64. max_tokens is required there, though it is not counted.
            using var request = ClaudePlatform.AmazonBedrock.Content(call.Body, call.Body["max_tokens"] is null ? new JsonObject { ["max_tokens"] = 1 } : []);
            var content = new PooledJsonContent(new JsonObject
            {
                ["input"] = new JsonObject { ["invokeModel"] = new JsonObject { ["body"] = Convert.ToBase64String(request.Written.Span) } },
            });
            return await CountTokensAsync(call, ModelAddress(call, "count-tokens", model), content, cancellationToken, static answer =>
                answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("inputTokens", out var tokens) && tokens.ValueKind == JsonValueKind.Number && tokens.TryGetInt64(out var count)
                    ? JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["input_tokens"] = count })
                    : throw new JsonException("The answer has no inputTokens."));
        }

        if (BedrockEndpoint.MantleBaseUrl(call.Provider.BaseUrl) is not { } mantle)
        {
            return ProviderFailure.EndpointNotSupported;
        }

        var provider = call.Provider;
        var counting = provider.View(ProviderType.Anthropic, $"{mantle}/anthropic/v1",
            provider.AuthMode == ProviderAuthMode.AwsAccessKey ? ProviderAuthMode.AwsAccessKey : ProviderAuthMode.XApiKeyHeader, provider.SupportedCapabilities, provider.Residency);
        var result = await CountTokensAsync(call with { Provider = counting }, ProviderTransport.BuildUri(counting.BaseUrl, ProviderTransport.UpstreamPath(call.Endpoint)),
            new PooledJsonContent(call.Body, FrozenSet<string>.Empty, new JsonObject { ["model"] = model }), cancellationToken);

        // Another host with a permission of its own: what goes wrong there says nothing about the endpoint that answers requests, so it must
        // not pause the provider or open its circuit. A request that is wrong in itself is still the client's to correct.
        return result is ProviderFailure { Kind: not FailureKind.ClientError } failure
            ? new ProviderFailure(failure.StatusCode, ProviderFailureCause.EndpointNotSupported, $"count_tokens:{failure.Reason}")
            : result;
    }

    /// <summary>A Chat Completions request through Converse, the answer or stream translated back.</summary>
    private async Task<ProviderResult> ConverseAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        JsonObject body;
        try
        {
            body = ConverseRequestTranslator.Translate(call.Body, call.Ignored);
        }
        catch (RequestTranslationException ex)
        {
            return Untranslatable(ex);
        }

        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(ModelAddress(call, call.Stream ? "converse-stream" : "converse"), new PooledJsonContent(body), call, timeout, cancellationToken,
            StreamFormat.AwsEvents);
        if (failure is not null)
        {
            return failure;
        }

        var created = _time.GetUtcNow().ToUnixTimeSeconds();
        var model = call.Deployment.UpstreamModel;
        if (call.Stream)
        {
            var acc = new UsageAccumulator();
            var translator = new ConverseStreamTranslator(acc, call.ClientRequestedStreamUsage, ConverseAnswer.Id(response!), model, created);
            return await OpenStreamAsync(response!, acc, translator.Translate, call, timeout, cancellationToken, StreamFormat.AwsEvents);
        }

        using (response)
        {
            return await ReadCompleteAsync(response!, call, (model, created), static (response, buffer, length, state) =>
            {
                var result = ConverseAnswer.Read(response, buffer.AsSpan(0, length), state.model, state.created);
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                return result;
            }, timeout.Token, cancellationToken);
        }
    }

    /// <summary>The OpenAI-compatible API of the runtime endpoint.</summary>
    private sealed class OpenAIRoute(ProviderHttpClient http) : OpenAICompatibleAdapter(http)
    {
        protected override Uri Address(ProviderCall call, GatewayEndpoint endpoint) =>
            ProviderTransport.BuildUri(call.Provider.BaseUrl, "openai/v1/" + ProviderTransport.UpstreamPath(endpoint));
    }
}

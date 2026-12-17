using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// Anthropic Messages API. Serves /v1/messages as passthrough (usage captured) and /v1/chat/completions by
/// translating OpenAI ⇄ Anthropic formats.
/// </summary>
public sealed class AnthropicAdapter(ProviderHttpClient http, TimeProvider time) : ProviderAdapterBase(http)
{
    /// <summary>Sent as <c>anthropic-version</c> by <see cref="ProviderAuth"/>.</summary>
    public const string ApiVersion = "2023-06-01";

    public override bool CanHandle(ProviderType type) => type == ProviderType.Anthropic;

    public override async Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var translate = call.Endpoint == GatewayEndpoint.ChatCompletions;
        if (call.Endpoint == GatewayEndpoint.AnthropicCountTokens)
        {
            return await CountTokensAsync(call, cancellationToken);
        }

        if (!translate && call.Endpoint != GatewayEndpoint.AnthropicMessages)
        {
            return ProviderFailure.EndpointNotSupported;
        }

        JsonObject body;
        try
        {
            body = translate ? AnthropicTranslator.ToMessagesRequest(call.Body, call.Deployment.UpstreamModel, call.PromptCaching) : call.Body;
        }
        catch (NotSupportedException ex)
        {
            return UnsupportedContent(ex);
        }

        // The timeout covers the headers and a complete answer; a stream lives as long as the client is connected.
        using var timeout = CreateTimeout(call, cancellationToken);
        var extraQuery = !translate && call.AnthropicBetaQuery ? "beta=true" : null;
        var (response, failure) = await SendRawAsync(ProviderTransport.BuildUri(call.Provider.BaseUrl, ProviderTransport.UpstreamPath(GatewayEndpoint.AnthropicMessages), extraQuery), body, call, timeout, cancellationToken);
        if (failure is not null)
        {
            return translate && failure.Body is not null
                ? new ProviderFailure(failure.StatusCode, failure.Kind, failure.Reason, AnthropicTranslator.ToOpenAIError(failure.Body), "application/json", failure.RetryAfter)
                : failure;
        }

        var now = time.GetUtcNow();
        var created = now.ToUnixTimeSeconds();
        var passthroughHeaders = translate ? null : ProviderTransport.AnthropicResponseHeaders(response!, now);
        if (!call.Stream)
        {
            using (response)
            {
                if (!translate)
                {
                    return await ReadCompleteAsync(response!, passthroughHeaders,
                        static (res, buffer, length, headers) =>
                            new ProviderJsonResult((int)res.StatusCode, buffer.AsMemory(0, length), ProviderJson.ReadUsage(buffer.AsSpan(0, length)), buffer, responseHeaders: headers),
                        timeout.Token, cancellationToken);
                }

                var result = await ReadJsonResultAsync(response!, timeout.Token, cancellationToken);
                if (result is not ProviderJsonResult raw)
                {
                    return result;
                }

                using (raw)
                {
                    if (JsonNode.Parse(raw.Body.Span) is not JsonObject msg)
                    {
                        return new ProviderJsonResult(raw.StatusCode, raw.Body.ToArray(), raw.Usage);
                    }

                    return new ProviderJsonResult(raw.StatusCode, JsonSerializer.SerializeToUtf8Bytes(AnthropicTranslator.ToChatCompletion(msg, created), Compact), raw.Usage);
                }
            }
        }

        var acc = new UsageAccumulator();
        IAsyncEnumerable<SseEvent> events;
        if (translate)
        {
            var translator = new AnthropicStreamTranslator(acc, call.ClientRequestedStreamUsage, created);
            events = StreamEvents(response!, translator.Translate, cancellationToken);
        }
        else
        {
            events = StreamEvents(response!, evt => Passthrough(evt, acc), cancellationToken);
        }

        return new ProviderStreamResult(events, acc, response, passthroughHeaders);
    }

    /// <summary>
    /// <c>/v1/messages/count_tokens</c>, passed through. The answer's <c>input_tokens</c> is a count, not consumption,
    /// so the result carries no usage.
    /// </summary>
    private async Task<ProviderResult> CountTokensAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeout(call, cancellationToken);
        var extraQuery = call.AnthropicBetaQuery ? "beta=true" : null;
        var (response, failure) = await SendRawAsync(ProviderTransport.BuildUri(call.Provider.BaseUrl, ProviderTransport.UpstreamPath(call.Endpoint), extraQuery), call.Body, call, timeout, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        using (response)
        {
            var headers = ProviderTransport.AnthropicResponseHeaders(response!, time.GetUtcNow());
            return await ReadCompleteAsync(response!, headers,
                static (response, buffer, length, passthroughHeaders) =>
                {
                    using var document = JsonDocument.Parse(buffer.AsMemory(0, length)); // validates; throws for invalid JSON
                    return new ProviderJsonResult((int)response.StatusCode, buffer.AsMemory(0, length), default, buffer, responseHeaders: passthroughHeaders);
                },
                timeout.Token, cancellationToken);
        }
    }

    internal static IEnumerable<SseEvent> Passthrough(SseEvent evt, UsageAccumulator acc)
    {
        // Fast paths by SSE event name (Anthropic always sends it, equal to the data's "type").
        switch (evt.EventName)
        {
            case "content_block_delta":
                acc.OutputCharacters += ProviderJson.AnthropicTextLength(evt.Data);
                return [evt];
            case "ping" or "content_block_start" or "content_block_stop" or "message_stop":
                return [evt];
        }

        try
        {
            if (JsonNode.Parse(evt.Data) is JsonObject data)
            {
                var type = data["type"]?.GetValue<string>();
                if (type == "message_start" && UsageParser.TryRead(data["message"]?["usage"], out var u))
                {
                    UsageParser.Apply(acc, u);
                }
                else if (type == "message_delta")
                {
                    UsageParser.ApplyAnthropicDelta(acc, data["usage"]);
                }
                else if (type == "content_block_delta" && (data["delta"]?["text"]) is JsonValue t && t.TryGetValue<string>(out var text))
                {
                    acc.OutputCharacters += text.Length;
                }
            }
        }
        catch (JsonException)
        {
        }

        return [evt];
    }
}

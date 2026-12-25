using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Requests;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// Claude's Messages API wherever it is served (<see cref="ClaudePlatform"/>): <c>/v1/messages</c> as passthrough with the usage read, and
/// <c>/v1/chat/completions</c> by translating between OpenAI's format and Anthropic's.
/// </summary>
public abstract class ClaudeAdapterBase(ProviderHttpClient http, TimeProvider time) : ProviderAdapterBase(http)
{
    /// <summary>Sends a Messages or a Chat Completions request to a Claude model at <paramref name="address"/>.</summary>
    protected async Task<ProviderResult> SendMessagesAsync(ProviderCall call, Uri address, ClaudePlatform platform, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(platform);
        var translate = call.Endpoint == GatewayEndpoint.ChatCompletions;
        var body = call.Body;
        IReadOnlySet<string>? leaveOut = null;
        JsonObject? add = null;
        try
        {
            if (translate)
            {
                body = AnthropicRequestTranslator.Translate(body, call.Deployment.UpstreamModel, call.PromptCaching, platform.FetchesUrls, call.Deployment.ModelName, call.Ignored);
            }
            else if (MessagesPolicyParameters.NotTaken(body, call.PolicyParameters, call.Deployment.ModelName) is { } notTaken)
            {
                leaveOut = notTaken;
                add = MessagesPolicyParameters.Effort(body, notTaken, call.Deployment.ModelName);
                call.Ignored?.UnionWith(notTaken.Where(name =>
                    body[name] is { } value && !ChatParameters.IsDefault(name, value) && !(name == "reasoning_effort" && add is not null)));
            }
        }
        catch (RequestTranslationException ex)
        {
            return Untranslatable(ex);
        }

        // The timeout covers the headers and a complete answer; a stream lives as long as the client is connected.
        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(address, platform.Content(body, add, leaveOut), call, timeout, cancellationToken, platform.Streams);
        if (failure is not null)
        {
            return translate ? Translated(failure) : failure;
        }

        var created = time.GetUtcNow().ToUnixTimeSeconds();
        if (!call.Stream)
        {
            using (response)
            {
                var result = await ReadJsonResultAsync(response!, call, timeout.Token, cancellationToken);
                if (!translate || result is not ProviderJsonResult raw)
                {
                    return result; // /v1/messages: passed through as received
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
        if (!translate)
        {
            return await OpenStreamAsync(response!, acc, evt => Passthrough(evt, acc), call, timeout, cancellationToken, platform.Streams);
        }

        var translator = new AnthropicStreamTranslator(acc, call.ClientRequestedStreamUsage, created);
        var opened = await OpenStreamAsync(response!, acc, translator.Translate, call, timeout, cancellationToken, platform.Streams);
        return opened is ProviderFailure failed ? Translated(failed) : opened;
    }

    /// <summary>
    /// <c>/v1/messages/count_tokens</c>, the answer passed through. Its <c>input_tokens</c> is a count, not consumption, so the
    /// result carries no usage. <paramref name="read"/> makes the answer of a platform that has another one.
    /// </summary>
    protected async Task<ProviderResult> CountTokensAsync(ProviderCall call, Uri address, HttpContent content, CancellationToken cancellationToken, Func<JsonElement, byte[]>? read = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(address, content, call, timeout, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        using (response)
        {
            return await ReadCompleteAsync(response!, call, read,
                static (response, buffer, length, read) =>
                {
                    using var document = JsonDocument.Parse(buffer.AsMemory(0, length)); // validates; throws for invalid JSON
                    if (read is null)
                    {
                        return new ProviderJsonResult((int)response.StatusCode, buffer.AsMemory(0, length), default, buffer);
                    }

                    var answer = read(document.RootElement);
                    System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                    return new ProviderJsonResult((int)response.StatusCode, answer, default);
                },
                timeout.Token, cancellationToken);
        }
    }

    /// <summary>The failure with its error body in OpenAI's shape.</summary>
    private static ProviderFailure Translated(ProviderFailure failure) =>
        failure.Body is null ? failure : failure.WithBody(AnthropicTranslator.ToOpenAIError(failure.Body), "application/json");

    /// <summary>Reads the usage of an event that is passed on as it is (null, see <see cref="ProviderAdapterBase.OpenStreamAsync"/>).</summary>
    internal static IEnumerable<SseEvent>? Passthrough(SseEvent evt, UsageAccumulator acc)
    {
        // Fast paths by SSE event name (Anthropic always sends it, equal to the data's "type").
        switch (evt.EventName)
        {
            case "content_block_delta":
                acc.OutputCharacters += ProviderJson.AnthropicTextLength(evt.Utf8.Span);
                return null;
            case "ping" or "content_block_start" or "content_block_stop" or "message_stop":
                return null;
        }

        try
        {
            if (JsonNode.Parse(evt.Utf8.Span) is JsonObject data)
            {
                var type = data["type"]?.GetValue<string>();
                if (type == "message_start" && UsageParser.TryRead(data["message"]?["usage"], out var u))
                {
                    UsageParser.Apply(acc, u);
                }
                else if (type == "message_delta" && data["usage"]?["output_tokens"] is { } outTokens)
                {
                    acc.OutputTokens = UsageParser.Long(outTokens);
                    acc.ReasoningTokens = UsageParser.Reasoning(data["usage"]?["output_tokens_details"]);
                    acc.Reported = true;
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

        return null;
    }
}

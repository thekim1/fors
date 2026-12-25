using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// Converse's answers in the shape of Chat Completions. Requests are translated by <see cref="ConverseRequestTranslator"/>, streams by
/// <see cref="ConverseStreamTranslator"/>. The model's reasoning is not passed on, as with Claude.
/// </summary>
internal static class ConverseAnswer
{
    public static JsonObject ToChatCompletion(JsonObject answer, string id, string model, long created)
    {
        var text = new StringBuilder();
        var toolCalls = new JsonArray();
        foreach (var block in (answer["output"]?["message"]?["content"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (block["text"] is JsonValue value && value.TryGetValue<string>(out var part))
            {
                text.Append(part);
            }
            else if (block["toolUse"] is JsonObject call)
            {
                toolCalls.Add(new JsonObject
                {
                    ["id"] = call["toolUseId"]?.DeepClone(),
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = call["name"]?.DeepClone(), ["arguments"] = call["input"]?.ToJsonString() ?? "{}" },
                });
            }
        }

        var message = new JsonObject { ["role"] = "assistant", ["content"] = text.Length > 0 ? text.ToString() : null };
        if (toolCalls.Count > 0)
        {
            message["tool_calls"] = toolCalls;
        }

        var result = new JsonObject
        {
            ["id"] = id,
            ["object"] = "chat.completion",
            ["created"] = created,
            ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["message"] = message,
                ["finish_reason"] = FinishReason(answer["stopReason"] is JsonValue reason && reason.TryGetValue<string>(out var stop) ? stop : null),
            }),
        };
        if (answer["usage"] is JsonObject usage)
        {
            result["usage"] = ChatCompletionUsage.ToJson(ReadUsage(usage));
        }

        return result;
    }

    /// <summary>
    /// The <c>finish_reason</c> of an answer. <c>length</c> says that it was cut short: the token limit, a full context window, or an answer that
    /// stopped following its format.
    /// </summary>
    public static string FinishReason(string? stopReason) => stopReason switch
    {
        "tool_use" => "tool_calls",
        "max_tokens" or "model_context_window_exceeded" or "malformed_model_output" or "malformed_tool_use" => "length",
        "guardrail_intervened" or "content_filtered" => "content_filter",
        _ => "stop",
    };

    /// <summary>Converse counts input that was read from or written to the prompt cache beside <c>inputTokens</c>.</summary>
    public static TokenUsage ReadUsage(JsonNode? usage)
    {
        if (usage is not JsonObject u)
        {
            return default;
        }

        var cacheRead = UsageParser.Long(u["cacheReadInputTokens"]);
        var cacheWrite = UsageParser.Long(u["cacheWriteInputTokens"]);
        return new TokenUsage(UsageParser.Long(u["inputTokens"]) + cacheRead + cacheWrite, cacheRead, UsageParser.Long(u["outputTokens"]), CacheWriteInputTokens: cacheWrite);
    }

    /// <summary>The id of an answer: the request id AWS gives in a header, which its support asks for.</summary>
    public static string Id(HttpResponseMessage response) =>
        "chatcmpl-" + (response.Headers.TryGetValues("x-amzn-requestid", out var values) && values.FirstOrDefault() is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N"));

    public static ProviderResult Read(HttpResponseMessage response, ReadOnlySpan<byte> body, string model, long created)
    {
        var answer = JsonNode.Parse(body) as JsonObject ?? throw new JsonException("Converse's answer is not an object.");
        return new ProviderJsonResult((int)response.StatusCode, JsonSerializer.SerializeToUtf8Bytes(ToChatCompletion(answer, Id(response), model, created)), ReadUsage(answer["usage"]));
    }
}

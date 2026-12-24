using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// The Messages API's answers and errors in the shape of Chat Completions. Requests are translated by
/// <see cref="AnthropicRequestTranslator"/>, streams by <see cref="AnthropicStreamTranslator"/>.
/// </summary>
public static class AnthropicTranslator
{
    public static JsonObject ToChatCompletion(JsonObject message, long created)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = new System.Text.StringBuilder();
        var toolCalls = new JsonArray();
        if (message["content"] is JsonArray content)
        {
            foreach (var block in content.OfType<JsonObject>())
            {
                switch (block["type"]?.GetValue<string>())
                {
                    case "text":
                        text.Append(block["text"]?.GetValue<string>());
                        break;
                    case "tool_use":
                        toolCalls.Add(new JsonObject
                        {
                            ["id"] = block["id"]?.DeepClone(),
                            ["type"] = "function",
                            ["function"] = new JsonObject
                            {
                                ["name"] = block["name"]?.DeepClone(),
                                ["arguments"] = block["input"]?.ToJsonString() ?? "{}",
                            },
                        });
                        break;
                }
            }
        }

        var msg = new JsonObject { ["role"] = "assistant", ["content"] = text.Length > 0 ? text.ToString() : null };
        if (toolCalls.Count > 0)
        {
            msg["tool_calls"] = toolCalls;
        }

        var result = new JsonObject
        {
            ["id"] = "chatcmpl-" + message["id"]?.GetValue<string>(),
            ["object"] = "chat.completion",
            ["created"] = created,
            ["model"] = message["model"]?.DeepClone(),
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["message"] = msg,
                ["finish_reason"] = MapStopReason(message["stop_reason"]?.GetValue<string>()),
            }),
        };

        if (UsageParser.TryRead(message["usage"], out var usage))
        {
            result["usage"] = ToOpenAIUsage(usage);
        }

        return result;
    }

    public static JsonObject ToOpenAIUsage(Domain.Usage.TokenUsage usage) => new()
    {
        ["prompt_tokens"] = usage.InputTokens,
        ["completion_tokens"] = usage.OutputTokens,
        ["total_tokens"] = usage.InputTokens + usage.OutputTokens,
        ["prompt_tokens_details"] = new JsonObject { ["cached_tokens"] = usage.CachedInputTokens },
    };

    /// <summary>Converts an Anthropic error body into an OpenAI-style error body.</summary>
    public static string ToOpenAIError(string? anthropicBody)
    {
        string message = "Upstream provider error";
        string type = "upstream_error";
        try
        {
            if (anthropicBody is not null && JsonNode.Parse(anthropicBody) is JsonObject body && body["error"] is JsonObject err)
            {
                message = TextOf(err["message"]) ?? message;
                type = TextOf(err["type"]) ?? type;
            }
        }
        catch (JsonException)
        {
        }

        return new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["type"] = type, ["code"] = null } }.ToJsonString();
    }

    /// <summary>
    /// The <c>finish_reason</c> of an answer. <c>length</c> says that it was cut short: the token limit, a full context window, or an
    /// answer that stopped following its JSON schema.
    /// </summary>
    public static string? MapStopReason(string? stopReason) => stopReason switch
    {
        null => null,
        "end_turn" or "stop_sequence" => "stop",
        "max_tokens" or "model_context_window_exceeded" or "schema_enforcement_failed" => "length",
        "tool_use" => "tool_calls",
        "refusal" => "content_filter",
        _ => "stop",
    };

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

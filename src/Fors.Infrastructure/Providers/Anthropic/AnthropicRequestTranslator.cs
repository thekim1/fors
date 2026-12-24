using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// A client's Chat Completions request as a Messages API request. Every parameter is translated, refused by name because Claude
/// has no counterpart and the answer would be another (<see cref="RequestTranslationException"/>), or ignored because it does not
/// change the answer. The table is in docs/calling-the-gateway.md; keep the two in step.
/// </summary>
public static class AnthropicRequestTranslator
{
    public const int DefaultMaxTokens = 4096;

    private static readonly FrozenSet<string> Translated = FrozenSet.Create(StringComparer.Ordinal,
        "model", "messages", "max_tokens", "max_completion_tokens", "temperature", "top_p", "top_k", "stop", "stream", "stream_options",
        "tools", "tool_choice", "parallel_tool_calls", "response_format", "reasoning_effort");

    /// <summary>Parameters for the provider's bookkeeping, routing or speed: the answer is as good without them.</summary>
    private static readonly FrozenSet<string> Ignored = FrozenSet.Create(StringComparer.Ordinal,
        "metadata", "prediction", "prompt_cache_key", "prompt_cache_retention", "safety_identifier", "seed", "service_tier", "store", "user");

    public static JsonObject Translate(JsonObject chat, string upstreamModel, PromptCacheMode caching = PromptCacheMode.Off)
    {
        ArgumentNullException.ThrowIfNull(chat);
        RefuseUnsupported(chat);

        var result = new JsonObject { ["model"] = upstreamModel };
        AnthropicMessages.Add(result, chat);
        result["max_tokens"] = (chat["max_completion_tokens"] ?? chat["max_tokens"])?.DeepClone() ?? DefaultMaxTokens;
        foreach (var name in (string[])["temperature", "top_p", "top_k"])
        {
            if (chat[name] is { } value)
            {
                result[name] = value.DeepClone();
            }
        }

        AddStop(result, chat);
        if (ChatFields.Flag(chat, "stream", ChatPath.Root) == true)
        {
            result["stream"] = true;
        }

        AddTools(result, chat);
        AddOutputConfig(result, chat);
        AddCacheMarkers(result, caching);
        return result;
    }

    /// <summary>Everything that is neither translated nor ignored, unless it has the value it would have when left out.</summary>
    private static void RefuseUnsupported(JsonObject chat)
    {
        foreach (var (name, value) in chat)
        {
            if (value is null || Translated.Contains(name) || Ignored.Contains(name) || IsDefault(name, value))
            {
                continue;
            }

            throw RequestTranslationException.Parameter(name, name switch
            {
                "n" => "Claude models give one answer to a request: 'n' must be 1.",
                "functions" or "function_call" => $"Claude models do not support '{name}'. Use 'tools' and 'tool_choice' instead.",
                _ => $"Claude models do not support '{name}' in Chat Completions. Leave it out, or use another model.",
            });
        }
    }

    private static bool IsDefault(string name, JsonNode value) => name switch
    {
        "n" => ChatFields.IsNumber(value, 1),
        "frequency_penalty" or "presence_penalty" or "top_logprobs" => ChatFields.IsNumber(value, 0),
        "logprobs" => value.GetValueKind() == JsonValueKind.False,
        "logit_bias" => value is JsonObject { Count: 0 },
        "functions" => value is JsonArray { Count: 0 },
        "modalities" => value is JsonArray { Count: 1 } modalities && IsText(modalities[0], "text"),
        "verbosity" => IsText(value, "medium"),
        _ => false,
    };

    private static bool IsText(JsonNode? node, string expected) => node is JsonValue value && value.TryGetValue<string>(out var text) && text == expected;

    private static void AddStop(JsonObject result, JsonObject chat)
    {
        switch (chat["stop"])
        {
            case null:
                break;
            case JsonArray sequences:
                result["stop_sequences"] = sequences.DeepClone();
                break;
            case JsonValue value when value.TryGetValue<string>(out var sequence):
                result["stop_sequences"] = new JsonArray(sequence);
                break;
            default:
                throw RequestTranslationException.Invalid("stop", "must be a string or an array of strings.");
        }
    }

    private static void AddTools(JsonObject result, JsonObject chat)
    {
        var tools = ChatFields.List(chat, "tools", ChatPath.Root);
        if (tools is not null)
        {
            var translated = new JsonArray();
            for (var i = 0; i < tools.Count; i++)
            {
                translated.Add(Tool(tools, i));
            }

            result["tools"] = translated;
        }

        var choice = ToolChoice(chat["tool_choice"]);
        if (ChatFields.Flag(chat, "parallel_tool_calls", ChatPath.Root) == false && tools is { Count: > 0 })
        {
            choice ??= new JsonObject { ["type"] = "auto" };
            if (!IsText(choice["type"], "none"))
            {
                choice["disable_parallel_tool_use"] = true;
            }
        }

        if (choice is not null)
        {
            result["tool_choice"] = choice;
        }
    }

    private static JsonObject Tool(JsonArray tools, int index)
    {
        var at = new ChatPath("tools", index);
        var tool = ChatFields.Item(tools, index, at);
        if (ChatFields.Text(tool, "type", at) is { } type && type != "function")
        {
            throw RequestTranslationException.Parameter(at.Of("type"), "Claude models can be sent only tools of type 'function' in Chat Completions.");
        }

        var function = ChatFields.RequiredObject(tool, "function", at);
        var result = new JsonObject
        {
            ["name"] = function["name"]?.DeepClone(),
            ["input_schema"] = function["parameters"]?.DeepClone() ?? new JsonObject { ["type"] = "object" },
        };
        if (function["description"] is { } description)
        {
            result["description"] = description.DeepClone();
        }

        if (function["strict"] is JsonValue strict && strict.TryGetValue<bool>(out var isStrict) && isStrict)
        {
            result["strict"] = true;
        }

        return result;
    }

    private static JsonObject? ToolChoice(JsonNode? choice) => choice switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var mode) => mode switch
        {
            "auto" => new JsonObject { ["type"] = "auto" },
            "required" => new JsonObject { ["type"] = "any" },
            "none" => new JsonObject { ["type"] = "none" },
            _ => throw RequestTranslationException.Invalid("tool_choice", "must be auto, required, none or a function."),
        },
        JsonObject named when named["function"] is JsonObject function => new JsonObject { ["type"] = "tool", ["name"] = function["name"]?.DeepClone() },
        JsonObject => throw RequestTranslationException.Parameter("tool_choice", "Claude models can be told to use one function, any or none in 'tool_choice', not a list of allowed tools or another type of tool."),
        _ => throw RequestTranslationException.Invalid("tool_choice", "must be a string or an object."),
    };

    /// <summary>
    /// <c>response_format</c> and <c>reasoning_effort</c>. Which schemas and efforts a model takes is for the provider to say: its refusal
    /// reaches the client.
    /// </summary>
    private static void AddOutputConfig(JsonObject result, JsonObject chat)
    {
        var config = new JsonObject();
        switch (ChatFields.Text(chat, "reasoning_effort", ChatPath.Root))
        {
            case null:
                break;
            case "none":
                result["thinking"] = new JsonObject { ["type"] = "disabled" };
                break;
            case "minimal":
                config["effort"] = "low"; // the lowest there is
                break;
            case var effort:
                config["effort"] = effort;
                break;
        }

        if (ChatFields.Object(chat, "response_format", ChatPath.Root) is { } format && OutputFormat(format) is { } outputFormat)
        {
            config["format"] = outputFormat;
        }

        if (config.Count > 0)
        {
            result["output_config"] = config;
        }
    }

    private static JsonObject? OutputFormat(JsonObject format)
    {
        var at = new ChatPath("response_format");
        switch (ChatFields.RequiredText(format, "type", at))
        {
            case "text":
                return null;
            case "json_schema":
                var definition = ChatFields.RequiredObject(format, "json_schema", at);
                var schema = ChatFields.RequiredObject(definition, "schema", new ChatPath("response_format", Child: "json_schema")).DeepClone();
                if (definition["description"] is { } description && schema["description"] is null)
                {
                    schema["description"] = description.DeepClone(); // the Messages API has no other place for it
                }

                return new JsonObject { ["type"] = "json_schema", ["schema"] = schema };
            case "json_object":
                throw RequestTranslationException.Parameter(at.Of("type"), "Claude models have no 'json_object' format. Use 'json_schema' with the schema of the answer you want.");
            default:
                throw RequestTranslationException.Parameter(at.Of("type"), "Claude models support 'text' and 'json_schema' as the type of 'response_format'.");
        }
    }

    /// <summary>
    /// Cache breakpoints, in Anthropic's prefix order (tools, system, messages): the last tool, the system prompt and,
    /// for <see cref="PromptCacheMode.Conversation"/>, the last block of the last message. Three of the four allowed.
    /// </summary>
    private static void AddCacheMarkers(JsonObject request, PromptCacheMode caching)
    {
        if (caching == PromptCacheMode.Off)
        {
            return;
        }

        if (request["tools"] is JsonArray { Count: > 0 } tools && tools[^1] is JsonObject lastTool)
        {
            lastTool["cache_control"] = Ephemeral();
        }

        if (request["system"] is JsonValue system && system.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text))
        {
            request["system"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["cache_control"] = Ephemeral() });
        }

        if (caching == PromptCacheMode.Conversation
            && request["messages"] is JsonArray { Count: > 0 } messages
            && messages[^1]?["content"] is JsonArray { Count: > 0 } content
            && content[^1] is JsonObject lastBlock)
        {
            lastBlock["cache_control"] = Ephemeral();
        }

        static JsonObject Ephemeral() => new() { ["type"] = "ephemeral" };
    }
}

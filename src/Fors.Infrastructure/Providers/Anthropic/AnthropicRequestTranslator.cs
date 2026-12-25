using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Fors.Domain.Providers;
using Fors.Domain.Requests;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// A client's Chat Completions request as a Messages API request that the model takes (<see cref="ClaudeModel"/>). A parameter is translated to what
/// comes closest, left out because the model does not have it, or refused by name because the client could not use the answer without it
/// (<see cref="ChatContent.IsEssential"/>). The table is in docs/calling-the-gateway.md; keep the two in step.
/// </summary>
public static class AnthropicRequestTranslator
{
    private static readonly FrozenSet<string> Translated = FrozenSet.Create(StringComparer.Ordinal,
        "model", "messages", "max_tokens", "max_completion_tokens", "temperature", "top_p", "top_k", "stop", "stream", "stream_options",
        "tools", "tool_choice", "parallel_tool_calls", "response_format", "reasoning_effort");

    /// <param name="fetchesUrls">Whether the platform fetches a picture from an address (<see cref="ClaudePlatform.FetchesUrls"/>).</param>
    /// <param name="modelName">The model's own name, when <paramref name="upstreamModel"/> is a deployment's.</param>
    /// <param name="ignored">Gets the names of the parameters that are left out.</param>
    public static JsonObject Translate(JsonObject chat, string upstreamModel, PromptCacheMode caching = PromptCacheMode.Off, bool fetchesUrls = true, string? modelName = null,
        ISet<string>? ignored = null)
    {
        ArgumentNullException.ThrowIfNull(chat);
        LeaveOutOrRefuse(chat, ignored);

        var model = ClaudeModel.Of(modelName ?? upstreamModel);
        var result = new JsonObject { ["model"] = upstreamModel };
        AnthropicMessages.Add(result, chat, fetchesUrls);
        result["max_tokens"] = (chat["max_completion_tokens"] ?? chat["max_tokens"])?.DeepClone() ?? model.DefaultMaxTokens;
        AddSampling(result, chat, model, ignored);
        AddStop(result, chat);
        if (ChatFields.Flag(chat, "stream", ChatPath.Root) == true)
        {
            result["stream"] = true;
        }

        var toolRequest = AddTools(result, chat, model);
        AddOutputConfig(result, chat, model, ignored);
        AddCacheMarkers(result, caching);
        if (toolRequest is not null)
        {
            AnthropicMessages.AddUserText(result, toolRequest); // behind the cache markers: the client's next request does not have it
        }

        return result;
    }

    /// <summary>What is not translated, unless it has the value it would have when left out.</summary>
    private static void LeaveOutOrRefuse(JsonObject chat, ISet<string>? ignored)
    {
        foreach (var (name, value) in chat)
        {
            if (value is null || Translated.Contains(name) || ChatParameters.IsDefault(name, value))
            {
                continue;
            }

            if (!ChatContent.IsEssential(name))
            {
                ignored?.Add(name);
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

    /// <summary>
    /// <c>temperature</c>, <c>top_p</c> and <c>top_k</c>, which Claude has up to version 4.6: a temperature of at most 1, and not together with
    /// <c>top_p</c>. The temperature is the one most clients mean when they send both.
    /// </summary>
    private static void AddSampling(JsonObject result, JsonObject chat, ClaudeModel model, ISet<string>? ignored)
    {
        foreach (var name in (string[])["temperature", "top_p", "top_k"])
        {
            if (chat[name] is not { } value)
            {
                continue;
            }

            if (!model.IsClaude)
            {
                result[name] = value.DeepClone();
                continue;
            }

            if (ChatParameters.IsDefault(name, value))
            {
                continue;
            }

            if (!model.TakesSampling || (name == "top_p" && result["temperature"] is not null))
            {
                ignored?.Add(name);
                continue;
            }

            result[name] = name == "temperature" && value is JsonValue number && number.TryGetValue<double>(out var temperature) && temperature > 1 ? 1 : value.DeepClone();
        }
    }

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

    /// <returns>What the model is to be asked in words when it cannot be forced to use a tool; null otherwise.</returns>
    private static string? AddTools(JsonObject result, JsonObject chat, ClaudeModel model)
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
        string? inWords = null;
        if (!model.CanBeForcedToUseTools && choice is not null && (ChatContent.IsText(choice["type"], "any") || ChatContent.IsText(choice["type"], "tool")))
        {
            // What Anthropic recommends for these models: the model is asked, which is no guarantee.
            inWords = choice["name"] is { } name ? $"Use the {name.GetValue<string>()} tool in your response." : "Use one of the tools in your response.";
            choice = new JsonObject { ["type"] = "auto" };
        }

        if (ChatFields.Flag(chat, "parallel_tool_calls", ChatPath.Root) == false && tools is { Count: > 0 })
        {
            choice ??= new JsonObject { ["type"] = "auto" };
            if (!ChatContent.IsText(choice["type"], "none"))
            {
                choice["disable_parallel_tool_use"] = true;
            }
        }

        if (choice is not null)
        {
            result["tool_choice"] = choice;
        }

        return inWords;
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
        JsonObject named when named["function"] is JsonObject function =>
            new JsonObject { ["type"] = "tool", ["name"] = ChatFields.RequiredText(function, "name", new ChatPath("tool_choice", Child: "function")) },
        JsonObject => throw RequestTranslationException.Parameter("tool_choice", "Claude models can be told to use one function, any or none in 'tool_choice', not a list of allowed tools or another type of tool."),
        _ => throw RequestTranslationException.Invalid("tool_choice", "must be a string or an object."),
    };

    /// <summary>
    /// <c>response_format</c> and <c>reasoning_effort</c>. Which schemas a model takes is for the provider to say: its refusal reaches the client.
    /// </summary>
    private static void AddOutputConfig(JsonObject result, JsonObject chat, ClaudeModel model, ISet<string>? ignored)
    {
        var config = new JsonObject();
        if (ChatFields.Text(chat, "reasoning_effort", ChatPath.Root) is { } reasoning)
        {
            if (reasoning == "none" && model.CanStopThinking)
            {
                result["thinking"] = new JsonObject { ["type"] = "disabled" };
            }
            else if (model.Effort(reasoning) is { } effort)
            {
                config["effort"] = effort;
            }
            else
            {
                ignored?.Add("reasoning_effort");
            }
        }

        if (ChatFields.Object(chat, "response_format", ChatPath.Root) is { } format)
        {
            if (ChatContent.IsText(format["type"], "json_object"))
            {
                AnthropicMessages.AddInstruction(result, ChatContent.JsonObjectInstruction);
            }
            else if (OutputFormat(format) is { } outputFormat)
            {
                config["format"] = outputFormat;
            }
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
            default:
                throw RequestTranslationException.Parameter(at.Of("type"), "Claude models support 'text', 'json_object' and 'json_schema' as the type of 'response_format'.");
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

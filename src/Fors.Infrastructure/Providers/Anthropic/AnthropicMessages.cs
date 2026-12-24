using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// The conversation of a Chat Completions request as the Messages API's <c>system</c> and <c>messages</c>: text, pictures, PDF and
/// text files, tool calls and their results. A message or part that Claude cannot be sent is refused with its path: leaving it out
/// would answer another question than the client's.
/// </summary>
internal static class AnthropicMessages
{
    public static void Add(JsonObject result, JsonObject chat)
    {
        var input = ChatFields.List(chat, "messages", ChatPath.Root) ?? throw RequestTranslationException.Invalid("messages", "is missing.");
        var system = new List<string>();
        var messages = new JsonArray();
        for (var i = 0; i < input.Count; i++)
        {
            var at = new ChatPath("messages", i);
            var message = ChatFields.Item(input, i, at);
            switch (ChatFields.RequiredText(message, "role", at))
            {
                case "system" or "developer":
                    if (TextOf(message["content"], at) is { Length: > 0 } instructions)
                    {
                        system.Add(instructions);
                    }

                    break;
                case "user":
                    var content = Blocks(message["content"], at);
                    if (content.Count == 0)
                    {
                        throw RequestTranslationException.Invalid(at.Of("content"), "is missing.");
                    }

                    Append(messages, "user", content);
                    break;
                case "assistant":
                    Append(messages, "assistant", AssistantBlocks(message, at));
                    break;
                case "tool":
                    Append(messages, "user", new JsonArray(new JsonObject
                    {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = message["tool_call_id"]?.DeepClone(),
                        ["content"] = ToolResult(message["content"], at),
                    }));
                    break;
                case "function":
                    throw RequestTranslationException.Content(at.Of("role"), "Claude models do not take messages with the role 'function'. Use 'tools', and the role 'tool' for their results.");
                default:
                    throw RequestTranslationException.Invalid(at.Of("role"), "must be system, developer, user, assistant or tool.");
            }
        }

        if (system.Count > 0)
        {
            result["system"] = string.Join("\n\n", system);
        }

        result["messages"] = messages;
    }

    /// <summary>Anthropic expects alternating roles: consecutive messages of the same role become one. An empty message is left out.</summary>
    private static void Append(JsonArray messages, string role, JsonArray blocks)
    {
        if (blocks.Count == 0)
        {
            return;
        }

        if (messages.Count > 0 && messages[^1] is JsonObject last && last["role"]!.GetValue<string>() == role && last["content"] is JsonArray existing)
        {
            foreach (var block in blocks.ToList())
            {
                blocks.Remove(block);
                existing.Add(block);
            }

            return;
        }

        messages.Add(new JsonObject { ["role"] = role, ["content"] = blocks });
    }

    private static JsonArray AssistantBlocks(JsonObject message, ChatPath at)
    {
        if (message["function_call"] is not null)
        {
            throw RequestTranslationException.Content(at.Of("function_call"), "Claude models do not take 'function_call'. Use 'tool_calls'.");
        }

        if (message["audio"] is not null)
        {
            throw RequestTranslationException.Content(at.Of("audio"), "Claude models do not accept audio. Choose a model that supports audio.");
        }

        var blocks = new JsonArray();
        var text = TextOf(message["content"], at);
        if (string.IsNullOrEmpty(text))
        {
            text = ChatFields.Text(message, "refusal", at); // what the assistant said when it said no
        }

        if (!string.IsNullOrEmpty(text))
        {
            blocks.Add(new JsonObject { ["type"] = "text", ["text"] = text });
        }

        if (ChatFields.List(message, "tool_calls", at) is { } calls)
        {
            for (var i = 0; i < calls.Count; i++)
            {
                blocks.Add(ToolUse(calls, i, at with { Child = "tool_calls", ChildIndex = i }));
            }
        }

        return blocks;
    }

    private static JsonObject ToolUse(JsonArray calls, int index, ChatPath at)
    {
        var call = ChatFields.Item(calls, index, at);
        if (ChatFields.Text(call, "type", at) is { } type && type != "function")
        {
            throw RequestTranslationException.Content(at.Of("type"), "Claude models can be sent only calls of type 'function'.");
        }

        var function = ChatFields.RequiredObject(call, "function", at);
        return new JsonObject
        {
            ["type"] = "tool_use",
            ["id"] = call["id"]?.DeepClone(),
            ["name"] = function["name"]?.DeepClone(),
            ["input"] = Arguments(function["arguments"], at),
        };
    }

    /// <summary>The arguments of a call, which Claude takes as an object. None at all (null or an empty string) is an empty object.</summary>
    private static JsonNode Arguments(JsonNode? arguments, ChatPath at)
    {
        switch (arguments)
        {
            case null:
                return new JsonObject();
            case JsonObject value:
                return value.DeepClone();
            case JsonValue value when value.TryGetValue<string>(out var text):
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new JsonObject();
                }

                try
                {
                    if (JsonNode.Parse(text) is JsonObject parsed)
                    {
                        return parsed;
                    }
                }
                catch (JsonException)
                {
                }

                break;
        }

        throw RequestTranslationException.Invalid(at.Of("function.arguments"), "must be a JSON object, written as a string.");
    }

    /// <summary>A tool's result: a string when it is only text, blocks when it has pictures or files.</summary>
    private static JsonNode ToolResult(JsonNode? content, ChatPath at)
    {
        if (content is not JsonArray)
        {
            return TextOf(content, at) ?? string.Empty;
        }

        var blocks = Blocks(content, at);
        return blocks.All(b => b!["type"]!.GetValue<string>() == "text")
            ? string.Join("\n", blocks.Select(b => b!["text"]!.GetValue<string>()))
            : blocks;
    }

    private static JsonArray Blocks(JsonNode? content, ChatPath message)
    {
        var blocks = new JsonArray();
        switch (content)
        {
            case null:
                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                blocks.Add(TextBlock(text));
                break;
            case JsonArray parts:
                for (var i = 0; i < parts.Count; i++)
                {
                    var at = message with { Child = "content", ChildIndex = i };
                    blocks.Add(Block(ChatFields.Item(parts, i, at), at));
                }

                break;
            default:
                throw WrongContent(message);
        }

        return blocks;
    }

    private static JsonObject Block(JsonObject part, ChatPath at) => ChatFields.RequiredText(part, "type", at) switch
    {
        "text" => TextBlock(ChatFields.RequiredText(part, "text", at)),
        "image_url" => new JsonObject { ["type"] = "image", ["source"] = ImageSource(part, at) },
        "file" => Document(ChatFields.RequiredObject(part, "file", at), at),
        "input_audio" => throw RequestTranslationException.Content(at.Of("type"), "Claude models do not accept audio. Choose a model that supports audio."),
        "video_url" or "input_video" => throw RequestTranslationException.Content(at.Of("type"), "Claude models do not accept video. Choose a model that supports video."),
        var other => throw RequestTranslationException.Content(at.Of("type"), $"Content of type '{other}' cannot be sent to a Claude model."),
    };

    private static JsonObject TextBlock(string text) => new() { ["type"] = "text", ["text"] = text };

    /// <summary>The text of a message that can have only text (system, developer and assistant); null when it has no content.</summary>
    private static string? TextOf(JsonNode? content, ChatPath message)
    {
        switch (content)
        {
            case null:
                return null;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return text;
            case JsonArray parts:
                var texts = new string[parts.Count];
                for (var i = 0; i < parts.Count; i++)
                {
                    var at = message with { Child = "content", ChildIndex = i };
                    var part = ChatFields.Item(parts, i, at);
                    texts[i] = ChatFields.RequiredText(part, "type", at) switch
                    {
                        "text" => ChatFields.RequiredText(part, "text", at),
                        "refusal" => ChatFields.RequiredText(part, "refusal", at),
                        var other => throw RequestTranslationException.Content(at.Of("type"), $"Content of type '{other}' can be sent to a Claude model only in user and tool messages."),
                    };
                }

                return string.Join("\n", texts);
            default:
                throw WrongContent(message);
        }
    }

    private static RequestTranslationException WrongContent(ChatPath message) =>
        RequestTranslationException.Invalid(message.Of("content"), "must be a string or an array of parts.");

    /// <summary>A picture as base64 (<c>data:image/png;base64,…</c>) or as an address that the provider fetches.</summary>
    private static JsonObject ImageSource(JsonObject part, ChatPath at)
    {
        // Some clients write the address directly in image_url.
        var url = part["image_url"] is JsonObject image
            ? ChatFields.RequiredText(image, "url", at with { Inner = "image_url" })
            : ChatFields.RequiredText(part, "image_url", at);
        if (!url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return new JsonObject { ["type"] = "url", ["url"] = url };
        }

        return DataUrl(url) is var (mediaType, data) && mediaType.Length > 0
            ? new JsonObject { ["type"] = "base64", ["media_type"] = mediaType, ["data"] = data }
            : throw RequestTranslationException.Invalid(at.Of("image_url.url"), "must be an address or data:image/…;base64,….");
    }

    /// <summary>
    /// OpenAI <c>{"type":"file","file":{"file_data":"data:…;base64,…","filename":…}}</c> → Anthropic <c>document</c>.
    /// Claude reads PDFs and plain text; other formats and OpenAI file ids cannot be forwarded.
    /// </summary>
    private static JsonObject Document(JsonObject file, ChatPath part)
    {
        var at = part with { Inner = "file" };
        var filename = ChatFields.Text(file, "filename", at);
        if (ChatFields.Text(file, "file_data", at) is not { Length: > 0 } fileData)
        {
            throw file["file_id"] is not null
                ? RequestTranslationException.Content(at.Of("file_id"), "OpenAI file references (file_id) cannot be used with a Claude model. Send the file as file_data instead.")
                : RequestTranslationException.Invalid(at.Of("file_data"), "is missing.");
        }

        // Some clients send bare base64 and let the file name carry the type.
        var (mediaType, data) = fileData.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            ? DataUrl(fileData) ?? throw NotBase64(at)
            : (Path.GetExtension(filename)?.ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".txt" or ".md" or ".csv" => "text/plain",
                _ => string.Empty,
            }, fileData);

        JsonObject source;
        if (mediaType == "application/pdf")
        {
            source = new JsonObject { ["type"] = "base64", ["media_type"] = mediaType, ["data"] = data };
        }
        else if (mediaType.StartsWith("text/", StringComparison.Ordinal))
        {
            try
            {
                source = new JsonObject { ["type"] = "text", ["media_type"] = "text/plain", ["data"] = Encoding.UTF8.GetString(Convert.FromBase64String(data)) };
            }
            catch (FormatException)
            {
                throw NotBase64(at);
            }
        }
        else
        {
            throw RequestTranslationException.Content(at.Of("file_data"),
                $"Claude models can read PDF and text files, not '{(mediaType.Length > 0 ? mediaType : Path.GetExtension(filename) is { Length: > 0 } extension ? extension : "unknown file type")}'.");
        }

        var block = new JsonObject { ["type"] = "document", ["source"] = source };
        if (!string.IsNullOrWhiteSpace(filename))
        {
            block["title"] = filename;
        }

        return block;
    }

    private static RequestTranslationException NotBase64(ChatPath file) =>
        RequestTranslationException.Invalid(file.Of("file_data"), "must be base64, alone or as data:…;base64,….");

    /// <summary>The media type and data of <c>data:&lt;media type&gt;;base64,&lt;data&gt;</c>; null for anything else.</summary>
    private static (string MediaType, string Data)? DataUrl(string url)
    {
        var comma = url.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0 || !url.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return (url[5..comma].Split(';')[0].ToLowerInvariant(), url[(comma + 1)..]);
    }
}

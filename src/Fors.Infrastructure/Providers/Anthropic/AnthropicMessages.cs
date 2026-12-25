using System.Text;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// The conversation of a Chat Completions request as the Messages API's <c>system</c> and <c>messages</c>: text, pictures, PDF and
/// text files, tool calls and their results. A message or part that Claude cannot be sent is refused with its path: leaving it out
/// would answer another question than the client's.
/// </summary>
internal static class AnthropicMessages
{
    private const string Model = "a Claude model";

    /// <param name="fetchesUrls">Whether the platform fetches a picture from an address (<see cref="ClaudePlatform.FetchesUrls"/>).</param>
    public static void Add(JsonObject result, JsonObject chat, bool fetchesUrls = true)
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
                    if (ChatContent.TextOf(message["content"], at, Model) is { Length: > 0 } instructions)
                    {
                        system.Add(instructions);
                    }

                    break;
                case "user":
                    var content = Blocks(message["content"], at, fetchesUrls);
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
                        ["content"] = ToolResult(message["content"], at, fetchesUrls),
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

    /// <summary>Adds the gateway's own <paramref name="text"/> after the client's instructions.</summary>
    public static void AddInstruction(JsonObject request, string text) =>
        request["system"] = request["system"] is { } instructions ? $"{instructions.GetValue<string>()}\n\n{text}" : text;

    /// <summary>Adds the gateway's own <paramref name="text"/> last in the conversation, as the user's.</summary>
    public static void AddUserText(JsonObject request, string text) => Append(request["messages"]!.AsArray(), "user", new JsonArray(TextBlock(text)));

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
        var text = ChatContent.TextOf(message["content"], at, Model);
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
            ["input"] = ChatContent.Arguments(function["arguments"], at),
        };
    }

    /// <summary>A tool's result: a string when it is only text, blocks when it has pictures or files.</summary>
    private static JsonNode ToolResult(JsonNode? content, ChatPath at, bool fetchesUrls)
    {
        if (content is not JsonArray)
        {
            return ChatContent.TextOf(content, at, Model) ?? string.Empty;
        }

        var blocks = Blocks(content, at, fetchesUrls);
        return blocks.All(b => b!["type"]!.GetValue<string>() == "text")
            ? string.Join("\n", blocks.Select(b => b!["text"]!.GetValue<string>()))
            : blocks;
    }

    private static JsonArray Blocks(JsonNode? content, ChatPath message, bool fetchesUrls)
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
                    blocks.Add(Block(ChatFields.Item(parts, i, at), at, fetchesUrls));
                }

                break;
            default:
                throw ChatContent.WrongContent(message);
        }

        return blocks;
    }

    private static JsonObject Block(JsonObject part, ChatPath at, bool fetchesUrls) => ChatFields.RequiredText(part, "type", at) switch
    {
        "text" => TextBlock(ChatFields.RequiredText(part, "text", at)),
        "image_url" => new JsonObject { ["type"] = "image", ["source"] = ImageSource(part, at, fetchesUrls) },
        "file" => Document(ChatFields.RequiredObject(part, "file", at), at),
        "input_audio" => throw RequestTranslationException.Content(at.Of("type"), "Claude models do not accept audio. Choose a model that supports audio."),
        "video_url" or "input_video" => throw RequestTranslationException.Content(at.Of("type"), "Claude models do not accept video. Choose a model that supports video."),
        var other => throw RequestTranslationException.Content(at.Of("type"), $"Content of type '{other}' cannot be sent to a Claude model."),
    };

    private static JsonObject TextBlock(string text) => new() { ["type"] = "text", ["text"] = text };

    /// <summary>A picture as base64 (<c>data:image/png;base64,…</c>) or as an address that the provider fetches.</summary>
    private static JsonObject ImageSource(JsonObject part, ChatPath at, bool fetchesUrls)
    {
        var url = ChatContent.ImageUrl(part, at);
        if (!ChatContent.IsDataUrl(url))
        {
            return fetchesUrls
                ? new JsonObject { ["type"] = "url", ["url"] = url }
                : throw RequestTranslationException.Content(at.Of("image_url.url"), "Claude models on Amazon Bedrock and Vertex AI cannot fetch pictures. Send the picture in the request, as data:image/…;base64,….");
        }

        return ChatContent.DataUrl(url) is var (mediaType, data) && mediaType.Length > 0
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
        var (mediaType, data) = ChatContent.IsDataUrl(fileData)
            ? ChatContent.DataUrl(fileData) ?? throw ChatContent.NotBase64(at)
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
                throw ChatContent.NotBase64(at);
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
}

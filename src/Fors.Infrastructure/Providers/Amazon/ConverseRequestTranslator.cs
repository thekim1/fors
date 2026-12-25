using System.Collections.Frozen;
using System.Text;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// A client's Chat Completions request as a request to Converse, Amazon Bedrock's own chat API. Every parameter is translated, refused
/// by name because Converse has no counterpart and the answer would be another (<see cref="RequestTranslationException"/>), or ignored
/// because it does not change the answer. The table is in docs/calling-the-gateway.md; keep the two in step.
/// </summary>
internal static class ConverseRequestTranslator
{
    private const string Model = "a model that is called through Amazon Bedrock's Converse API";

    private static readonly FrozenSet<string> Translated = FrozenSet.Create(StringComparer.Ordinal,
        "model", "messages", "max_tokens", "max_completion_tokens", "temperature", "top_p", "stop", "stream", "stream_options",
        "tools", "tool_choice", "response_format", "reasoning_effort");

    /// <summary>Parameters for the provider's bookkeeping, routing or speed: the answer is as good without them.</summary>
    private static readonly FrozenSet<string> Ignored = FrozenSet.Create(StringComparer.Ordinal,
        "metadata", "prediction", "prompt_cache_key", "prompt_cache_retention", "safety_identifier", "seed", "service_tier", "store", "user");

    /// <summary>The picture formats Converse knows, by media type.</summary>
    private static readonly FrozenDictionary<string, string> Pictures = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["image/png"] = "png", ["image/jpeg"] = "jpeg", ["image/jpg"] = "jpeg", ["image/gif"] = "gif", ["image/webp"] = "webp",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The document formats Converse knows, by media type and by file name extension.</summary>
    private static readonly FrozenDictionary<string, string> Documents = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["application/pdf"] = "pdf", [".pdf"] = "pdf",
        ["text/plain"] = "txt", [".txt"] = "txt",
        ["text/markdown"] = "md", [".md"] = "md",
        ["text/csv"] = "csv", [".csv"] = "csv",
        ["text/html"] = "html", [".html"] = "html", [".htm"] = "html",
        ["application/msword"] = "doc", [".doc"] = "doc",
        ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = "docx", [".docx"] = "docx",
        ["application/vnd.ms-excel"] = "xls", [".xls"] = "xls",
        ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = "xlsx", [".xlsx"] = "xlsx",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static JsonObject Translate(JsonObject chat)
    {
        ArgumentNullException.ThrowIfNull(chat);
        RefuseUnsupported(chat);
        var result = new JsonObject();
        AddMessages(result, chat);
        AddInferenceConfig(result, chat);
        AddTools(result, chat);
        AddOutputConfig(result, chat);
        return result;
    }

    /// <summary>Everything that is neither translated nor ignored, unless it has the value it would have when left out.</summary>
    private static void RefuseUnsupported(JsonObject chat)
    {
        foreach (var (name, value) in chat)
        {
            if (value is null || Translated.Contains(name) || Ignored.Contains(name) || ChatContent.IsDefault(name, value)
                || (name == "parallel_tool_calls" && ChatFields.Flag(chat, name, ChatPath.Root) == true))
            {
                continue;
            }

            throw RequestTranslationException.Parameter(name, name switch
            {
                "n" => "Amazon Bedrock gives one answer to a request: 'n' must be 1.",
                "functions" or "function_call" => $"Amazon Bedrock's Converse API does not support '{name}'. Use 'tools' and 'tool_choice' instead.",
                "parallel_tool_calls" => "Amazon Bedrock's Converse API cannot be told to call one tool at a time. Leave 'parallel_tool_calls' out, or use another model.",
                _ => $"Amazon Bedrock's Converse API does not support '{name}'. Leave it out, or use another model.",
            });
        }
    }

    private static void AddMessages(JsonObject result, JsonObject chat)
    {
        var input = ChatFields.List(chat, "messages", ChatPath.Root) ?? throw RequestTranslationException.Invalid("messages", "is missing.");
        var system = new JsonArray();
        var messages = new JsonArray();
        var documents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < input.Count; i++)
        {
            var at = new ChatPath("messages", i);
            var message = ChatFields.Item(input, i, at);
            switch (ChatFields.RequiredText(message, "role", at))
            {
                case "system" or "developer":
                    if (ChatContent.TextOf(message["content"], at, Model) is { } instructions && !string.IsNullOrWhiteSpace(instructions))
                    {
                        system.Add(TextBlock(instructions));
                    }

                    break;
                case "user":
                    var content = Blocks(message["content"], at, documents);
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
                        ["toolResult"] = new JsonObject
                        {
                            ["toolUseId"] = message["tool_call_id"]?.DeepClone(),
                            ["content"] = ToolResult(message["content"], at, documents),
                        },
                    }));
                    break;
                case "function":
                    throw RequestTranslationException.Content(at.Of("role"), "Amazon Bedrock's Converse API does not take messages with the role 'function'. Use 'tools', and the role 'tool' for their results.");
                default:
                    throw RequestTranslationException.Invalid(at.Of("role"), "must be system, developer, user, assistant or tool.");
            }
        }

        if (system.Count > 0)
        {
            result["system"] = system;
        }

        result["messages"] = messages;
    }

    /// <summary>Converse wants the roles to alternate: consecutive messages of the same role become one. An empty message is left out.</summary>
    private static void Append(JsonArray messages, string role, JsonArray blocks)
    {
        if (blocks.Count == 0)
        {
            return;
        }

        if (messages.Count > 0 && messages[^1] is JsonObject last && last["role"]!.GetValue<string>() == role)
        {
            var existing = last["content"]!.AsArray();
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
        foreach (var name in (string[])["function_call", "audio"])
        {
            if (message[name] is not null)
            {
                throw RequestTranslationException.Content(at.Of(name), $"Amazon Bedrock's Converse API does not take '{name}' in an assistant message.");
            }
        }

        var blocks = new JsonArray();
        var text = ChatContent.TextOf(message["content"], at, Model);
        if (string.IsNullOrWhiteSpace(text))
        {
            text = ChatFields.Text(message, "refusal", at); // what the assistant said when it said no
        }

        if (!string.IsNullOrWhiteSpace(text)) // Converse refuses a blank text
        {
            blocks.Add(TextBlock(text));
        }

        if (ChatFields.List(message, "tool_calls", at) is { } calls)
        {
            for (var i = 0; i < calls.Count; i++)
            {
                var path = at with { Child = "tool_calls", ChildIndex = i };
                var call = ChatFields.Item(calls, i, path);
                if (ChatFields.Text(call, "type", path) is { } type && type != "function")
                {
                    throw RequestTranslationException.Content(path.Of("type"), "Amazon Bedrock's Converse API takes only calls of type 'function'.");
                }

                var function = ChatFields.RequiredObject(call, "function", path);
                blocks.Add(new JsonObject
                {
                    ["toolUse"] = new JsonObject
                    {
                        ["toolUseId"] = call["id"]?.DeepClone(),
                        ["name"] = function["name"]?.DeepClone(),
                        ["input"] = ChatContent.Arguments(function["arguments"], path),
                    },
                });
            }
        }

        return blocks;
    }

    /// <summary>A tool's result as blocks. A result without text is an empty list: Converse refuses a blank text.</summary>
    private static JsonArray ToolResult(JsonNode? content, ChatPath at, HashSet<string> documents)
    {
        var blocks = Blocks(content, at, documents);
        for (var i = blocks.Count - 1; i >= 0; i--)
        {
            if (blocks[i]!["text"] is JsonValue text && string.IsNullOrWhiteSpace(text.GetValue<string>()))
            {
                blocks.RemoveAt(i);
            }
        }

        return blocks;
    }

    private static JsonArray Blocks(JsonNode? content, ChatPath message, HashSet<string> documents)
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
                    blocks.Add(Block(ChatFields.Item(parts, i, at), at, documents));
                }

                break;
            default:
                throw ChatContent.WrongContent(message);
        }

        return blocks;
    }

    private static JsonObject Block(JsonObject part, ChatPath at, HashSet<string> documents) => ChatFields.RequiredText(part, "type", at) switch
    {
        "text" => TextBlock(ChatFields.RequiredText(part, "text", at)),
        "image_url" => Picture(part, at),
        "file" => Document(ChatFields.RequiredObject(part, "file", at), at with { Inner = "file" }, documents),
        "input_audio" => Audio(ChatFields.RequiredObject(part, "input_audio", at), at with { Inner = "input_audio" }),
        var other => throw RequestTranslationException.Content(at.Of("type"), $"Content of type '{other}' cannot be sent to {Model}."),
    };

    private static JsonObject TextBlock(string text) => new() { ["text"] = text };

    private static JsonObject Picture(JsonObject part, ChatPath at)
    {
        var url = ChatContent.ImageUrl(part, at);
        if (!ChatContent.IsDataUrl(url))
        {
            throw RequestTranslationException.Content(at.Of("image_url.url"), "Amazon Bedrock cannot fetch pictures. Send the picture in the request, as data:image/…;base64,….");
        }

        var (mediaType, data) = ChatContent.DataUrl(url) ?? throw RequestTranslationException.Invalid(at.Of("image_url.url"), "must be data:image/…;base64,….");
        return Pictures.TryGetValue(mediaType, out var format)
            ? Media("image", format, data)
            : throw RequestTranslationException.Content(at.Of("image_url.url"), "Amazon Bedrock's Converse API takes pictures as PNG, JPEG, GIF or WebP.");
    }

    /// <summary>OpenAI <c>{"file_data":"data:…;base64,…","filename":…}</c> → a document with a name, which Converse requires.</summary>
    private static JsonObject Document(JsonObject file, ChatPath at, HashSet<string> documents)
    {
        var filename = ChatFields.Text(file, "filename", at);
        if (ChatFields.Text(file, "file_data", at) is not { Length: > 0 } fileData)
        {
            throw file["file_id"] is not null
                ? RequestTranslationException.Content(at.Of("file_id"), "OpenAI file references (file_id) cannot be used on Amazon Bedrock. Send the file as file_data instead.")
                : RequestTranslationException.Invalid(at.Of("file_data"), "is missing.");
        }

        // Some clients send bare base64 and let the file name carry the type.
        var (mediaType, data) = ChatContent.IsDataUrl(fileData) ? ChatContent.DataUrl(fileData) ?? throw ChatContent.NotBase64(at) : (string.Empty, fileData);
        var extension = Path.GetExtension(filename)?.ToLowerInvariant() ?? string.Empty;
        if (!Documents.TryGetValue(mediaType, out var format) && !Documents.TryGetValue(extension, out format))
        {
            throw RequestTranslationException.Content(at.Of("file_data"),
                "Amazon Bedrock's Converse API reads PDF, Word, Excel, CSV, HTML, Markdown and text files, not this type of file.");
        }

        var document = Media("document", format, data);
        document["document"]!["name"] = DocumentName(filename, documents);
        return document;
    }

    /// <summary>
    /// A file's name as Converse takes it: letters and digits, single spaces, hyphens, parentheses and square brackets, and no two the same in a
    /// request. The extension is said by the format.
    /// </summary>
    private static string DocumentName(string? filename, HashSet<string> taken)
    {
        const int maxLength = 190; // of 200, with room for the number
        var name = new StringBuilder();
        foreach (var c in Path.GetFileNameWithoutExtension(filename) ?? string.Empty)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '(' or ')' or '[' or ']')
            {
                name.Append(c);
            }
            else if (name.Length > 0 && name[^1] != ' ')
            {
                name.Append(' ');
            }

            if (name.Length == maxLength)
            {
                break;
            }
        }

        var clean = name.ToString().Trim();
        if (clean.Length == 0)
        {
            clean = "document";
        }

        var unique = clean;
        for (var number = 2; !taken.Add(unique); number++)
        {
            unique = $"{clean} ({number})";
        }

        return unique;
    }

    private static JsonObject Audio(JsonObject audio, ChatPath at) =>
        Media("audio", ChatFields.RequiredText(audio, "format", at), ChatFields.RequiredText(audio, "data", at));

    private static JsonObject Media(string kind, string format, string data) => new()
    {
        [kind] = new JsonObject { ["format"] = format, ["source"] = new JsonObject { ["bytes"] = data } },
    };

    private static void AddInferenceConfig(JsonObject result, JsonObject chat)
    {
        var config = new JsonObject();
        foreach (var (name, value) in ((string, JsonNode?)[])[("maxTokens", chat["max_completion_tokens"] ?? chat["max_tokens"]), ("temperature", chat["temperature"]), ("topP", chat["top_p"])])
        {
            if (value is not null)
            {
                config[name] = value.DeepClone();
            }
        }

        switch (chat["stop"])
        {
            case null or JsonArray { Count: 0 }:
                break;
            case JsonArray sequences:
                config["stopSequences"] = sequences.DeepClone();
                break;
            case JsonValue value when value.TryGetValue<string>(out var sequence):
                config["stopSequences"] = new JsonArray(sequence);
                break;
            default:
                throw RequestTranslationException.Invalid("stop", "must be a string or an array of strings.");
        }

        if (config.Count > 0)
        {
            result["inferenceConfig"] = config;
        }
    }

    private static void AddTools(JsonObject result, JsonObject chat)
    {
        var tools = ChatFields.List(chat, "tools", ChatPath.Root);
        var choice = ToolChoice(chat["tool_choice"], out var none);
        if (tools is not { Count: > 0 })
        {
            return;
        }

        if (none)
        {
            // Converse cannot be told not to use a tool. Without tools it uses none, but then it takes no conversation where one was used.
            if (HasToolCalls(result))
            {
                throw RequestTranslationException.Parameter("tool_choice", "Amazon Bedrock's Converse API has no 'none' for a conversation in which tools were used. Leave 'tool_choice' out, or use another model.");
            }

            return;
        }

        var translated = new JsonArray();
        for (var i = 0; i < tools.Count; i++)
        {
            translated.Add(new JsonObject { ["toolSpec"] = Tool(tools, i) });
        }

        var config = new JsonObject { ["tools"] = translated };
        if (choice is not null)
        {
            config["toolChoice"] = choice;
        }

        result["toolConfig"] = config;
    }

    private static bool HasToolCalls(JsonObject request) =>
        request["messages"]!.AsArray().Any(message => message!["content"]!.AsArray().Any(block => block!["toolUse"] is not null || block["toolResult"] is not null));

    private static JsonObject Tool(JsonArray tools, int index)
    {
        var at = new ChatPath("tools", index);
        var tool = ChatFields.Item(tools, index, at);
        if (ChatFields.Text(tool, "type", at) is { } type && type != "function")
        {
            throw RequestTranslationException.Parameter(at.Of("type"), "Amazon Bedrock's Converse API takes only tools of type 'function'.");
        }

        var function = ChatFields.RequiredObject(tool, "function", at);
        var result = new JsonObject
        {
            ["name"] = function["name"]?.DeepClone(),
            ["inputSchema"] = new JsonObject { ["json"] = function["parameters"]?.DeepClone() ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() } },
        };
        if (function["description"] is JsonValue description && description.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
        {
            result["description"] = text;
        }

        if (function["strict"] is JsonValue strict && strict.TryGetValue<bool>(out var isStrict) && isStrict)
        {
            result["strict"] = true;
        }

        return result;
    }

    private static JsonObject? ToolChoice(JsonNode? choice, out bool none)
    {
        none = ChatContent.IsText(choice, "none");
        return choice switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var mode) => mode switch
            {
                "none" => null,
                "auto" => new JsonObject { ["auto"] = new JsonObject() },
                "required" => new JsonObject { ["any"] = new JsonObject() },
                _ => throw RequestTranslationException.Invalid("tool_choice", "must be auto, required, none or a function."),
            },
            JsonObject named when named["function"] is JsonObject function => new JsonObject { ["tool"] = new JsonObject { ["name"] = function["name"]?.DeepClone() } },
            JsonObject => throw RequestTranslationException.Parameter("tool_choice", "Amazon Bedrock's Converse API can be told to use one function or any in 'tool_choice', not a list of allowed tools or another type of tool."),
            _ => throw RequestTranslationException.Invalid("tool_choice", "must be a string or an object."),
        };
    }

    /// <summary>
    /// <c>response_format</c> and <c>reasoning_effort</c>. Whether a model takes them is for Bedrock to say: its refusal reaches the client.
    /// </summary>
    private static void AddOutputConfig(JsonObject result, JsonObject chat)
    {
        var config = new JsonObject();
        switch (ChatFields.Text(chat, "reasoning_effort", ChatPath.Root))
        {
            case null:
                break;
            case "none":
                throw RequestTranslationException.Parameter("reasoning_effort", "Amazon Bedrock's Converse API cannot turn reasoning off. Leave 'reasoning_effort' out, or use another model.");
            case "minimal":
                config["effort"] = "low"; // the lowest there is
                break;
            case var effort:
                config["effort"] = effort;
                break;
        }

        if (ChatFields.Object(chat, "response_format", ChatPath.Root) is { } format && TextFormat(format) is { } textFormat)
        {
            config["textFormat"] = textFormat;
        }

        if (config.Count > 0)
        {
            result["outputConfig"] = config;
        }
    }

    private static JsonObject? TextFormat(JsonObject format)
    {
        var at = new ChatPath("response_format");
        switch (ChatFields.RequiredText(format, "type", at))
        {
            case "text":
                return null;
            case "json_schema":
                var definition = ChatFields.RequiredObject(format, "json_schema", at);
                var schema = new JsonObject
                {
                    ["schema"] = ChatFields.RequiredObject(definition, "schema", new ChatPath("response_format", Child: "json_schema")).ToJsonString(),
                };
                foreach (var name in (string[])["name", "description"])
                {
                    if (definition[name] is { } value)
                    {
                        schema[name] = value.DeepClone();
                    }
                }

                return new JsonObject { ["type"] = "json_schema", ["structure"] = new JsonObject { ["jsonSchema"] = schema } };
            case "json_object":
                throw RequestTranslationException.Parameter(at.Of("type"), "Amazon Bedrock's Converse API has no 'json_object' format. Use 'json_schema' with the schema of the answer you want.");
            default:
                throw RequestTranslationException.Parameter(at.Of("type"), "Amazon Bedrock's Converse API supports 'text' and 'json_schema' as the type of 'response_format'.");
        }
    }
}

using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>What every translation of a Chat Completions conversation reads in the same way.</summary>
internal static class ChatContent
{
    /// <summary>What a model without OpenAI's <c>json_object</c> format is told instead, after the client's own instructions.</summary>
    public const string JsonObjectInstruction = "Your answer must be one valid JSON object and nothing else: no text before or after it, and no code fence around it.";

    /// <summary>
    /// Parameters that ask for another kind of answer: several at once, sound, what a search of the web found, calls in the form that came before
    /// <c>tools</c>, or one call at a time.
    /// </summary>
    private static readonly FrozenSet<string> Essential = FrozenSet.Create(StringComparer.Ordinal,
        "function_call", "functions", "modalities", "n", "parallel_tool_calls", "web_search_options");

    /// <summary>
    /// The text of a message that can have only text (system, developer and assistant); null when it has no content. <paramref name="model"/> is
    /// what the refusal of another part calls the model (<c>a Claude model</c>).
    /// </summary>
    public static string? TextOf(JsonNode? content, ChatPath message, string model)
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
                        var other => throw RequestTranslationException.Content(at.Of("type"), $"Content of type '{other}' can be sent to {model} only in user and tool messages."),
                    };
                }

                return string.Join("\n", texts);
            default:
                throw WrongContent(message);
        }
    }

    public static RequestTranslationException WrongContent(ChatPath message) =>
        RequestTranslationException.Invalid(message.Of("content"), "must be a string or an array of parts.");

    /// <summary>The arguments of a tool call as an object. None at all (null or an empty string) is an empty object.</summary>
    public static JsonNode Arguments(JsonNode? arguments, ChatPath at)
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

    /// <summary>The address in an <c>image_url</c> part. Some clients write it directly in <c>image_url</c> instead of in its <c>url</c>.</summary>
    public static string ImageUrl(JsonObject part, ChatPath at) => part["image_url"] is JsonObject image
        ? ChatFields.RequiredText(image, "url", at with { Inner = "image_url" })
        : ChatFields.RequiredText(part, "image_url", at);

    public static bool IsDataUrl(string url) => url.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The media type and data of <c>data:&lt;media type&gt;;base64,&lt;data&gt;</c>; null for anything else.</summary>
    public static (string MediaType, string Data)? DataUrl(string url)
    {
        var comma = url.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0 || !IsDataUrl(url) || !url.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return (url[5..comma].Split(';')[0].ToLowerInvariant(), url[(comma + 1)..]);
    }

    public static RequestTranslationException NotBase64(ChatPath file) =>
        RequestTranslationException.Invalid(file.Of("file_data"), "must be base64, alone or as data:…;base64,….");

    public static bool IsText(JsonNode? node, string expected) => node is JsonValue value && value.TryGetValue<string>(out var text) && text == expected;

    /// <summary>
    /// Whether a model that does not have the parameter <paramref name="name"/> must not get the request: a client could not use the answer it got
    /// without it, so another target is tried. Every other parameter that a model lacks is left out, also one that only another server knows: the
    /// answer is still of the kind that the client expects.
    /// </summary>
    public static bool IsEssential(string name) => Essential.Contains(name);

    /// <summary>Whether the request limits the model to one tool call at a time. Without tools there is nothing to limit.</summary>
    public static bool WantsOneToolCall(JsonObject chat) =>
        ChatFields.Flag(chat, "parallel_tool_calls", ChatPath.Root) == false && chat["tools"] is JsonArray { Count: > 0 };
}

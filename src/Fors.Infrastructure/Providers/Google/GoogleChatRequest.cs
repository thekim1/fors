using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// A client's request to one of Google's models as the OpenAI-compatible endpoints take it. The Gemini API refuses the whole request for a
/// parameter it does not know; Vertex AI ignores the parameter without a word. So every parameter of OpenAI's is passed on, refused by name because the
/// answer would be another (<see cref="RequestTranslationException"/>), or left out because it does not change the answer. The table is in
/// docs/calling-the-gateway.md; keep the two in step.
/// </summary>
internal static class GoogleChatRequest
{
    /// <summary>Parameters for the provider's bookkeeping, routing or speed, which neither endpoint has: the answer is as good without them.</summary>
    private static readonly FrozenSet<string> Ignored = FrozenSet.Create(StringComparer.Ordinal,
        "metadata", "prediction", "prompt_cache_key", "prompt_cache_retention", "safety_identifier", "store");

    /// <summary>
    /// OpenAI's parameters that the Gemini API answers with "Unknown name". Others are passed on: it checks the names itself, so one that Google
    /// adds works without a new version of the gateway.
    /// </summary>
    private static readonly FrozenSet<string> UnknownToGemini = FrozenSet.Create(StringComparer.Ordinal,
        "frequency_penalty", "function_call", "functions", "logit_bias", "logprobs", "top_k", "top_logprobs", "verbosity", "web_search_options");

    /// <summary>What Vertex AI documents for Google's models. It ignores anything else, so anything else is refused here.</summary>
    private static readonly FrozenSet<string> KnownToVertex = FrozenSet.Create(StringComparer.Ordinal,
        "model", "messages", "max_tokens", "max_completion_tokens", "temperature", "top_p", "n", "stop", "stream", "stream_options", "seed",
        "frequency_penalty", "presence_penalty", "tools", "tool_choice", "response_format", "reasoning_effort", "modalities", "functions", "function_call",
        "web_search_options", "extra_body");

    /// <summary>The request to the OpenAI-compatible endpoint of the Gemini API, or with <paramref name="vertex"/> of Vertex AI.</summary>
    public static PooledJsonContent Content(JsonObject chat, ModelDeployment deployment, bool vertex)
    {
        CheckNames(chat);
        var platform = vertex ? "Vertex AI" : "The Gemini API";
        var leaveOut = LeftOut(chat, vertex, platform);
        CheckTools(chat, vertex, platform);
        var replace = new JsonObject();
        if (vertex)
        {
            replace["model"] = VertexEndpoint.PublisherModel(deployment.UpstreamModel);
            if (chat["web_search_options"] is JsonObject search)
            {
                replace["web_search_options"] = SearchOptions(search);
            }
        }

        if (chat["stream_options"] is not null)
        {
            replace["stream_options"] = new JsonObject { ["include_usage"] = true }; // the only one Google knows
        }

        using var changes = new TemporaryChanges();
        if (chat["messages"] is JsonArray messages)
        {
            SendFilesAsMedia(messages, changes);
            if (GeminiEndpoint.NeedsThoughtSignatures(deployment))
            {
                ToolCallSignatures.AddMissing(messages, changes);
            }
        }

        return new PooledJsonContent(chat, leaveOut, replace);
    }

    /// <summary>An embeddings request to the Gemini API, which refuses the fields that say who asks and what the texts are for.</summary>
    public static PooledJsonContent Embeddings(JsonObject body)
    {
        CheckNames(body);
        if (body["input_type"] is not null)
        {
            throw RequestTranslationException.Parameter("input_type", "The Gemini API does not support 'input_type' in embeddings. Leave it out, or use another model.");
        }

        return new PooledJsonContent(body, EmbeddingsLeftOut, []);
    }

    /// <summary>An image request to the Gemini API, which refuses some of OpenAI's parameters even with the value they have when left out.</summary>
    public static PooledJsonContent Images(JsonObject body)
    {
        CheckNames(body);
        var leaveOut = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in body)
        {
            if (!ImageDefaults.TryGetValue(name, out var usual))
            {
                continue;
            }

            if (value is not null && value.ToJsonString() != usual)
            {
                throw RequestTranslationException.Parameter(name, $"The Gemini API does not support '{name}' for images. Leave it out, or use another model.");
            }

            leaveOut.Add(name);
        }

        return new PooledJsonContent(body, leaveOut, []);
    }

    /// <summary>
    /// Google reads a parameter in camel case as well (<c>maxTokens</c>), which the gateway does not: its limits, budgets and permissions go by the
    /// names that OpenAI has. So another spelling is refused.
    /// </summary>
    public static void CheckNames(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        foreach (var (name, _) in body)
        {
            if (name.Any(char.IsAsciiLetterUpper))
            {
                throw RequestTranslationException.Parameter(name, $"The parameter '{name}' is not known. OpenAI's parameters are written in lower case, with underscores between the words.");
            }
        }
    }

    private static readonly FrozenSet<string> EmbeddingsLeftOut = FrozenSet.Create(StringComparer.Ordinal, "input_type", "user");

    /// <summary>OpenAI's image parameters that the Gemini API answers with "Unknown name", with the value each has when it is left out.</summary>
    private static readonly FrozenDictionary<string, string> ImageDefaults = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["background"] = "\"auto\"", ["moderation"] = "\"auto\"", ["output_compression"] = "100", ["output_format"] = "\"png\"", ["partial_images"] = "0", ["stream"] = "false",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static HashSet<string> LeftOut(JsonObject chat, bool vertex, string platform)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in chat)
        {
            if (vertex ? KnownToVertex.Contains(name) : !UnknownToGemini.Contains(name) && !Ignored.Contains(name) && name != "seed")
            {
                continue;
            }

            // A seed asks for the same answer again "as far as possible", which the Gemini API leaves at that; Vertex AI has no service tiers or user.
            if (value is not null && !Ignored.Contains(name) && !ChatContent.IsDefault(name, value) && !(vertex ? name is "service_tier" or "user" : name == "seed")
                && !(name == "parallel_tool_calls" && ChatFields.Flag(chat, name, ChatPath.Root) == true))
            {
                throw RequestTranslationException.Parameter(name, name switch
                {
                    "functions" or "function_call" => $"{platform} does not support '{name}'. Use 'tools' and 'tool_choice' instead.",
                    "parallel_tool_calls" => $"{platform} cannot tell Google's models to call one tool at a time. Leave 'parallel_tool_calls' out, or use another model.",
                    _ => $"{platform} does not support '{name}' in Chat Completions. Leave it out, or use another model.",
                });
            }

            result.Add(name);
        }

        return result;
    }

    private static void CheckTools(JsonObject chat, bool vertex, string platform)
    {
        if (ChatFields.List(chat, "tools", ChatPath.Root) is { } tools)
        {
            for (var i = 0; i < tools.Count; i++)
            {
                var at = new ChatPath("tools", i);
                if (ChatFields.Text(ChatFields.Item(tools, i, at), "type", at) is { } type && type != "function")
                {
                    throw RequestTranslationException.Parameter(at.Of("type"), $"{platform} takes only tools of type 'function' in 'tools'."
                        + (vertex ? " Google's own tools go in 'extra_body.google.tools'." : string.Empty));
                }
            }
        }

        if (chat["tool_choice"] is JsonObject choice && ChatFields.Text(choice, "type", new ChatPath("tool_choice")) != "function")
        {
            throw RequestTranslationException.Parameter("tool_choice", $"{platform} can be told to use one function or any in 'tool_choice', not a list of allowed tools or another type of tool.");
        }
    }

    /// <summary>Vertex AI searches with Google and has no settings for it: one that would be ignored is refused.</summary>
    private static JsonObject SearchOptions(JsonObject options)
    {
        foreach (var (name, value) in options)
        {
            if (value is not null && !(name == "search_context_size" && ChatContent.IsText(value, "medium")))
            {
                throw RequestTranslationException.Parameter($"web_search_options.{name}", $"Vertex AI does not support '{name}' in 'web_search_options'. Leave it out, or use another model.");
            }
        }

        return [];
    }

    /// <summary>
    /// A <c>file</c> part becomes an <c>image_url</c> part with the file as a data URL: that is how Google's OpenAI-compatible endpoints take a
    /// file of any type.
    /// </summary>
    private static void SendFilesAsMedia(JsonArray messages, TemporaryChanges changes)
    {
        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i] is not JsonObject message || message["content"] is not JsonArray parts)
            {
                continue;
            }

            for (var j = 0; j < parts.Count; j++)
            {
                if (parts[j] is JsonObject part && ChatContent.IsText(part["type"], "file"))
                {
                    var at = new ChatPath("messages", i, "content", j);
                    var url = FileUrl(ChatFields.RequiredObject(part, "file", at), at with { Inner = "file" });
                    changes.Set(parts, j, new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = url } });
                }
            }
        }
    }

    private static string FileUrl(JsonObject file, ChatPath at)
    {
        if (ChatFields.Text(file, "file_data", at) is not { Length: > 0 } data)
        {
            throw file["file_id"] is not null
                ? RequestTranslationException.Content(at.Of("file_id"), "OpenAI file references (file_id) cannot be used with Google's models. Send the file as file_data instead.")
                : RequestTranslationException.Invalid(at.Of("file_data"), "is missing.");
        }

        if (ChatContent.IsDataUrl(data))
        {
            return data;
        }

        // Some clients send bare base64 and let the file name carry the type.
        return Path.GetExtension(ChatFields.Text(file, "filename", at))?.ToLowerInvariant() switch
        {
            ".pdf" => $"data:application/pdf;base64,{data}",
            ".txt" or ".md" or ".csv" => $"data:text/plain;base64,{data}",
            _ => throw RequestTranslationException.Content(at.Of("file_data"), "The type of the file is not known. Send it as data:<media type>;base64,<data>."),
        };
    }
}

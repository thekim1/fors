using System.Collections.Frozen;
using System.Text.Json;

namespace Fors.Domain.Requests;

/// <summary>
/// Which endpoints have a setting, and where. An administrator writes a request policy once, mostly in the words of Chat Completions, for keys that may also
/// make embeddings, pictures and speech, and OpenAI, Amazon and Google refuse a whole request for one setting that it does not have.
/// </summary>
public static class EndpointSettings
{
    [Flags]
    private enum Kinds
    {
        Text = 1,
        Embeddings = 2,
        Pictures = 4,
        Speech = 8,
        Documents = 16,
        Others = 32,
        All = Text | Embeddings | Pictures | Speech | Documents | Others,
    }

    /// <summary>The settings for writing text, as the chat APIs and the usual servers of open models call them.</summary>
    private static readonly FrozenSet<string> ForText = FrozenSet.Create(StringComparer.Ordinal,
        "audio", "chat_template_kwargs", "extra_body", "frequency_penalty", "function_call", "functions", "logit_bias", "logprobs", "metadata", "min_p", "modalities", "output_config",
        "parallel_tool_calls", "prediction", "presence_penalty", "prompt_cache_key", "prompt_cache_options", "prompt_cache_retention", "reasoning", "reasoning_effort",
        "repetition_penalty", "seed", "service_tier", "stop", "stop_sequences", "temperature", "text", "thinking", "top_k", "top_logprobs", "top_p", "verbosity");

    /// <summary>
    /// Whether a request to <paramref name="endpoint"/> has the setting. A name that is not known here may be one of the provider's own, and counts as one it has.
    /// </summary>
    public static bool Has(GatewayEndpoint endpoint, string name, JsonElement value) => (KindOf(endpoint) & KindsWith(name, value.ValueKind)) != 0;

    /// <summary>
    /// Where another chat API has the setting that Chat Completions calls <paramref name="name"/>: the object it is in, and its name there. Null when that API has it
    /// by the same name, or not at all.
    /// </summary>
    public static (string Parent, string Name)? PlaceIn(GatewayEndpoint endpoint, string name) => (endpoint, name) switch
    {
        (GatewayEndpoint.Responses, "reasoning_effort") => ("reasoning", "effort"),
        (GatewayEndpoint.Responses, "response_format") => ("text", "format"),
        (GatewayEndpoint.Responses, "verbosity") => ("text", "verbosity"),
        (GatewayEndpoint.AnthropicMessages, "reasoning_effort") => ("output_config", "effort"),
        _ => null,
    };

    private static Kinds KindOf(GatewayEndpoint endpoint) => endpoint switch
    {
        GatewayEndpoint.ChatCompletions or GatewayEndpoint.Responses or GatewayEndpoint.AnthropicMessages => Kinds.Text,
        GatewayEndpoint.Embeddings => Kinds.Embeddings,
        GatewayEndpoint.ImageGenerations or GatewayEndpoint.ImageEdits => Kinds.Pictures,
        GatewayEndpoint.AudioSpeech => Kinds.Speech,
        GatewayEndpoint.DocumentConversion => Kinds.Documents,
        _ => Kinds.Others,
    };

    /// <summary>Some names mean one thing for text and another for a picture or speech, and the type of the value tells which.</summary>
    private static Kinds KindsWith(string name, JsonValueKind type) => (name, type) switch
    {
        ("user", _) => Kinds.Text | Kinds.Embeddings | Kinds.Pictures,
        ("n" or "safety_identifier", _) => Kinds.Text | Kinds.Pictures,
        ("dimensions" or "encoding_format" or "input_type", _) => Kinds.Embeddings,
        ("size" or "style" or "output_compression" or "partial_images", _) => Kinds.Pictures,
        ("quality", _) => Kinds.Pictures | Kinds.Documents,
        ("voice" or "stream_format", _) => Kinds.Speech,
        ("response_format" or "output_format" or "moderation", JsonValueKind.Object) => Kinds.Text,
        ("response_format" or "output_format", JsonValueKind.String) => Kinds.Pictures | Kinds.Speech, // png, mp3
        ("moderation", JsonValueKind.String) => Kinds.Pictures, // low, auto
        ("speed", JsonValueKind.Number) => Kinds.Speech,
        ("speed", JsonValueKind.String) => Kinds.Text, // fast
        _ => ForText.Contains(name) ? Kinds.Text : Kinds.All,
    };
}

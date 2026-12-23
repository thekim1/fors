using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fors.AdminApi.Catalog.Availability;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Reads one entry of a model list. The formats differ, but the field names do not clash, so one reader covers the OpenAI,
/// Anthropic, OpenRouter and Ollama ones. Few entries say what a model does, so its kind is told from its name.
/// </summary>
internal static partial class ModelEntry
{
    /// <summary>Models the gateway has no endpoint for (speech synthesis, video, moderation, chat with audio).</summary>
    [GeneratedRegex(@"(^|[-/])(tts|sora)|moderation|audio", RegexOptions.IgnoreCase)]
    private static partial Regex UnsupportedModel();

    /// <summary>Image generation and editing, served by /v1/images/generations and /v1/images/edits.</summary>
    [GeneratedRegex(@"(^|[-/])(dall-e|gpt-image|chatgpt-image|imagen|flux|stable-diffusion|sdxl)", RegexOptions.IgnoreCase)]
    private static partial Regex ImageModel();

    /// <summary>Speech to text, served by /v1/audio/transcriptions, /v1/audio/translations and live on /v1/realtime.</summary>
    [GeneratedRegex(@"whisper|transcribe", RegexOptions.IgnoreCase)]
    private static partial Regex TranscriptionModel();

    /// <summary>Live speech translation (interpreting), served by /v1/realtime/translations.</summary>
    [GeneratedRegex(@"realtime-translate|live-translate", RegexOptions.IgnoreCase)]
    private static partial Regex SpeechTranslationModel();

    /// <summary>Rerankers (bge-reranker, Cohere rerank, jina-reranker …), served by /v1/rerank.</summary>
    [GeneratedRegex(@"rerank", RegexOptions.IgnoreCase)]
    private static partial Regex RerankModel();

    /// <summary>Realtime conversation models, served by /v1/realtime.</summary>
    [GeneratedRegex(@"realtime", RegexOptions.IgnoreCase)]
    private static partial Regex RealtimeModel();

    [GeneratedRegex(@"^(o\d|gpt-[5-9])", RegexOptions.IgnoreCase)]
    private static partial Regex ReasoningModel();

    /// <summary>The entry's model; null without an id. <paramref name="capabilities"/>: what the provider reports beside the list.</summary>
    public static DiscoveredModel? Map(JsonObject item, params string[] capabilities)
    {
        var id = Text(item, "id") ?? Text(item, "model") ?? Text(item, "name");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var model = Named(id);
        return model with
        {
            DisplayName = Text(item, "display_name") ?? id,
            Kind = model.Kind == ModelKind.Chat && capabilities.Contains("embedding") ? ModelKind.Embedding : model.Kind,
            ContextWindow = Context(Number(item, "context_length") ?? Number(item, "max_input_tokens") ?? Number(item, "context_window")),
            Features = [.. Features(capabilities.Concat(ReportedFeatures(item))).Where(f => f is not ("completion" or "insert"))],
            Price = Price(item),
            RetiresOn = ModelListing.RetiresOn(item),
        };
    }

    /// <summary>What the name alone says about a model.</summary>
    public static DiscoveredModel Named(string id) => new(
        id, id, KindOf(id), ReasoningModel().IsMatch(id) ? ParameterProfile.OpenAIReasoning : ParameterProfile.Standard,
        ContextWindow: null, Features: [], Price: null, AlreadyAdded: false);

    private static ModelKind KindOf(string id) =>
        RerankModel().IsMatch(id) ? ModelKind.Rerank
        : ImageModel().IsMatch(id) ? ModelKind.Image
        : TranscriptionModel().IsMatch(id) ? ModelKind.Transcription
        : SpeechTranslationModel().IsMatch(id) ? ModelKind.SpeechTranslation
        : RealtimeModel().IsMatch(id) ? ModelKind.Realtime
        : id.Contains("embed", StringComparison.OrdinalIgnoreCase) ? ModelKind.Embedding
        : ModelKind.Chat;

    /// <summary>A model whose name says it is something the gateway cannot serve, unless the provider says what it is.</summary>
    public static bool IsUnsupported(DiscoveredModel model) => model.Kind == ModelKind.Chat && UnsupportedModel().IsMatch(model.Id);

    public static int? Context(long? tokens) => tokens is > 0 and <= int.MaxValue ? (int)tokens : null;

    /// <summary>Capability tags in the gateway's words, each once and in order.</summary>
    public static string[] Features(IEnumerable<string> reported) =>
        [.. reported.Select(Normalize).Distinct().Order()];

    private static string Normalize(string feature) => feature.Trim().ToLowerInvariant() switch
    {
        "image" or "image output" or "image generation" => "image generation",
        "image input" or "images" or "vision" => "vision",
        "tool use" or "tool calling" or "tools" => "tools",
        "reasoning" or "thinking" => "thinking",
        var other => other,
    };

    /// <summary>Anthropic-style <c>capabilities</c> flags and OpenRouter-style <c>architecture.input_modalities</c>.</summary>
    private static IEnumerable<string> ReportedFeatures(JsonObject item)
    {
        if (item["capabilities"] is JsonObject capabilities)
        {
            foreach (var (name, value) in capabilities)
            {
                if (value is JsonObject flag && flag["supported"] is JsonValue s && s.TryGetValue<bool>(out var on) && on)
                {
                    yield return name.Replace('_', ' ');
                }
            }
        }
        if (item["architecture"]?["input_modalities"] is JsonArray modalities)
        {
            foreach (var modality in modalities.OfType<JsonValue>())
            {
                if (modality.TryGetValue<string>(out var name) && name != "text")
                {
                    yield return $"{name} input";
                }
            }
        }
    }

    /// <summary>OpenRouter-style pricing is USD per token as strings; convert to USD per million tokens.</summary>
    private static PriceRates? Price(JsonObject item)
    {
        if (item["pricing"] is not JsonObject pricing)
        {
            return null;
        }
        decimal? PerMillion(string key) =>
            pricing[key] is JsonValue v && v.TryGetValue<string>(out var s) && decimal.TryParse(s, CultureInfo.InvariantCulture, out var d)
                ? Math.Round(d * 1_000_000m, 4)
                : null;
        var input = PerMillion("prompt");
        var output = PerMillion("completion");
        return input is null || output is null
            ? null
            : new PriceRates(input.Value, PerMillion("input_cache_read") ?? input.Value, output.Value);
    }

    public static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long? Number(JsonObject o, string key) => o[key] switch
    {
        JsonValue v when v.TryGetValue<long>(out var l) => l,
        JsonValue v when v.TryGetValue<string>(out var s) && long.TryParse(s, CultureInfo.InvariantCulture, out var l) => l,
        _ => null,
    };
}

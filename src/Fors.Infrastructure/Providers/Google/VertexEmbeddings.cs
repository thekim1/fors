using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// The embedding formats of Google's models on Vertex AI: <c>:predict</c> takes several texts for the text-embedding models and one for
/// gemini-embedding-001, and later Gemini models have <c>:embedContent</c> with one. A text that is too long is refused rather than cut,
/// which would give a vector of something else than the client sent.
/// </summary>
internal static class VertexEmbeddings
{
    /// <summary>Google takes 250 texts and 20,000 tokens in a call. A token has a character at least, so this many characters are never too much.</summary>
    private const int MaxTexts = 250;
    private const int MaxCharacters = 20_000;

    /// <summary>Cohere's names for what a text is for, which the gateway takes for every provider, as Google calls them.</summary>
    private static readonly Dictionary<string, string> TaskTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["search_document"] = "RETRIEVAL_DOCUMENT", ["search_query"] = "RETRIEVAL_QUERY",
    };

    public static string Address(string model) => $"{model}:{(IsEmbedContent(model) ? "embedContent" : "predict")}";

    private static bool IsEmbedContent(string model) =>
        model.StartsWith("gemini-embedding-", StringComparison.OrdinalIgnoreCase) && !model.StartsWith("gemini-embedding-001", StringComparison.OrdinalIgnoreCase);

    /// <summary>The bodies of the calls it takes to embed the texts.</summary>
    public static IReadOnlyList<EmbeddingsBatch> Batches(EmbeddingsRequest request, string model)
    {
        if (IsEmbedContent(model))
        {
            if (request.InputType is not null)
            {
                throw RequestTranslationException.Parameter("input_type", "This model takes no 'input_type': say in the text what it is for, as Google describes.");
            }

            return [.. request.Texts.Select((text, index) => new EmbeddingsBatch(index, 1, EmbedContent(text, request.Dimensions)))];
        }

        var several = !model.StartsWith("gemini-embedding-", StringComparison.OrdinalIgnoreCase);
        var batches = new List<EmbeddingsBatch>();
        for (var start = 0; start < request.Texts.Count;)
        {
            var count = 1;
            for (long characters = request.Texts[start].Length; several && start + count < request.Texts.Count && count < MaxTexts; count++)
            {
                characters += request.Texts[start + count].Length;
                if (characters > MaxCharacters)
                {
                    break;
                }
            }

            batches.Add(new EmbeddingsBatch(start, count, Predict(request, start, count)));
            start += count;
        }

        return batches;
    }

    private static JsonObject Predict(EmbeddingsRequest request, int start, int count)
    {
        var instances = new JsonArray();
        for (var i = start; i < start + count; i++)
        {
            var instance = new JsonObject { ["content"] = request.Texts[i] };
            if (request.InputType is { } type)
            {
                instance["task_type"] = TaskTypes.GetValueOrDefault(type, type.ToUpperInvariant());
            }

            instances.Add(instance);
        }

        var parameters = new JsonObject { ["autoTruncate"] = false };
        if (request.Dimensions is { } length)
        {
            parameters["outputDimensionality"] = length;
        }

        return new JsonObject { ["instances"] = instances, ["parameters"] = parameters };
    }

    private static JsonObject EmbedContent(string text, int? dimensions)
    {
        var body = new JsonObject { ["content"] = Content(text) };
        if (dimensions is { } length)
        {
            body["embedContentConfig"] = new JsonObject { ["outputDimensionality"] = length };
        }

        return body;
    }

    /// <summary>A text as Google's own endpoints take it.</summary>
    internal static JsonObject Content(string text) => new() { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) };

    /// <summary>See <see cref="EmbeddingsReader"/>.</summary>
    public static void Read(HttpResponseMessage response, JsonElement root, EmbeddingsBatch batch, EmbeddingsRequest request, EmbeddingsAnswer answer)
    {
        if (root.TryGetProperty("embedding", out var embedding))
        {
            // This model cuts what is too long, and says so.
            if (root.TryGetProperty("truncated", out var truncated) && truncated.ValueKind == JsonValueKind.True)
            {
                throw RequestTranslationException.Content("input", "A text is longer than the model takes. Split it, or use another model.");
            }

            answer.Set(batch.Start, Vector(embedding));
            answer.AddTokens(PromptTokens(root), Texts());
            return;
        }

        if (!root.TryGetProperty("predictions", out var predictions) || predictions.ValueKind != JsonValueKind.Array || predictions.GetArrayLength() != batch.Count)
        {
            throw new JsonException("The answer does not have a vector for each text.");
        }

        var index = batch.Start;
        long? tokens = 0;
        foreach (var prediction in predictions.EnumerateArray())
        {
            if (prediction.ValueKind != JsonValueKind.Object || !prediction.TryGetProperty("embeddings", out var embeddings))
            {
                throw new JsonException("The answer does not have a vector for each text.");
            }

            answer.Set(index++, Vector(embeddings));
            tokens += embeddings.TryGetProperty("statistics", out var statistics) ? Number(statistics, "token_count") : null;
        }

        answer.AddTokens(tokens, Texts());

        IEnumerable<string> Texts() => request.Texts.Skip(batch.Start).Take(batch.Count);
    }

    /// <summary>The tokens of the whole call, or null when the answer does not say.</summary>
    internal static long? PromptTokens(JsonElement root) => root.TryGetProperty("usageMetadata", out var usage) ? Number(usage, "promptTokenCount") : null;

    internal static JsonElement Vector(JsonElement embedding) =>
        embedding.ValueKind == JsonValueKind.Object && embedding.TryGetProperty("values", out var values) ? values : throw new JsonException("The answer has no vector.");

    /// <summary>A count, which Google writes with or without decimals.</summary>
    private static long? Number(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? (long)value.GetDouble() : null;
}

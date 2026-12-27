using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// Google's own embedding format on the Gemini API, <c>:batchEmbedContents</c>. The OpenAI-compatible endpoint gives the same vectors, but
/// neither the tokens they cost nor the <c>index</c> of the first one.
/// </summary>
internal static class GeminiEmbeddings
{
    /// <summary>Google refuses a call with more.</summary>
    private const int MaxTexts = 100;

    /// <summary>The bodies of the calls it takes to embed the texts.</summary>
    public static IReadOnlyList<EmbeddingsBatch> Batches(EmbeddingsRequest request, string model)
    {
        if (request.InputType is not null)
        {
            throw GoogleChatRequest.InputTypeNotSupported();
        }

        var batches = new List<EmbeddingsBatch>();
        for (var start = 0; start < request.Texts.Count; start += MaxTexts)
        {
            var count = Math.Min(MaxTexts, request.Texts.Count - start);
            var requests = new JsonArray();
            for (var i = start; i < start + count; i++)
            {
                requests.Add(EmbedContent(request.Texts[i], model, request.Dimensions));
            }

            batches.Add(new EmbeddingsBatch(start, count, new JsonObject { ["requests"] = requests }));
        }

        return batches;
    }

    private static JsonObject EmbedContent(string text, string model, int? dimensions)
    {
        var body = new JsonObject { ["model"] = $"models/{model}", ["content"] = VertexEmbeddings.Content(text) };
        if (dimensions is { } length)
        {
            // Not in embedContentConfig, as Google documents: gemini-embedding-001 ignores it there without a word.
            body["outputDimensionality"] = length;
        }

        return body;
    }

    /// <summary>See <see cref="EmbeddingsReader"/>. The tokens are those of the whole call; gemini-embedding-001 does not report any.</summary>
    public static void Read(HttpResponseMessage response, JsonElement root, EmbeddingsBatch batch, EmbeddingsRequest request, EmbeddingsAnswer answer)
    {
        if (!root.TryGetProperty("embeddings", out var embeddings) || embeddings.ValueKind != JsonValueKind.Array || embeddings.GetArrayLength() != batch.Count)
        {
            throw new JsonException("The answer does not have a vector for each text.");
        }

        var index = batch.Start;
        foreach (var embedding in embeddings.EnumerateArray())
        {
            answer.Set(index++, VertexEmbeddings.Vector(embedding));
        }

        answer.AddTokens(VertexEmbeddings.PromptTokens(root), request.Texts.Skip(batch.Start).Take(batch.Count));
    }
}

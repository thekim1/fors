using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// The embedding formats of Amazon Bedrock's InvokeModel, which are the publishers' own: Amazon Titan takes one text at a time, Cohere Embed up to
/// 96. A text that is too long is refused by Bedrock rather than cut, which would give a vector of something else than the client sent.
/// </summary>
internal static class BedrockEmbeddings
{
    /// <summary>Cohere's limit for one call.</summary>
    private const int CohereTexts = 96;

    /// <summary>The tokens InvokeModel counted, for the models that say nothing about them in the answer.</summary>
    private const string InputTokensHeader = "x-amzn-bedrock-input-token-count";

    public static bool IsCohere(string modelId) => modelId.StartsWith("cohere.", StringComparison.Ordinal);

    /// <summary>The bodies of the calls it takes to embed the texts, each with where its first text is and how many it has.</summary>
    public static IReadOnlyList<EmbeddingsBatch> Batches(EmbeddingsRequest request, string modelId)
    {
        if (!IsCohere(modelId))
        {
            var isV2 = modelId.StartsWith("amazon.titan-embed-text-v2", StringComparison.Ordinal);
            if (!isV2)
            {
                request.RefuseDimensions();
            }

            return [.. request.Texts.Select((text, index) => new EmbeddingsBatch(index, 1, Titan(text, request.Dimensions)))];
        }

        var hasDimensions = !modelId.StartsWith("cohere.embed-english-v3", StringComparison.Ordinal) && !modelId.StartsWith("cohere.embed-multilingual-v3", StringComparison.Ordinal);
        if (!hasDimensions)
        {
            request.RefuseDimensions();
        }

        return
        [
            .. request.Texts.Chunk(CohereTexts).Select((texts, index) => new EmbeddingsBatch(index * CohereTexts, texts.Length, Cohere(texts, request))),
        ];
    }

    /// <summary>Titan embeds a search and what is searched in alike, so a request's <c>input_type</c> makes no difference to it.</summary>
    private static JsonObject Titan(string text, int? dimensions)
    {
        var body = new JsonObject { ["inputText"] = text };
        if (dimensions is { } length)
        {
            body["dimensions"] = length;
        }

        return body;
    }

    private static JsonObject Cohere(string[] texts, EmbeddingsRequest request)
    {
        var body = new JsonObject
        {
            ["texts"] = new JsonArray([.. texts.Select(text => JsonValue.Create(text))]),
            // Required. Most texts are embedded to be searched in; a client that embeds the search itself says so.
            ["input_type"] = request.InputType ?? "search_document",
            ["truncate"] = "NONE",
        };
        if (request.Dimensions is { } length)
        {
            body["output_dimension"] = length;
        }

        return body;
    }

    /// <summary>See <see cref="EmbeddingsReader"/>.</summary>
    public static void Read(HttpResponseMessage response, JsonElement root, EmbeddingsBatch batch, EmbeddingsRequest request, EmbeddingsAnswer answer)
    {
        long? tokens = response.Headers.TryGetValues(InputTokensHeader, out var values) && long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var counted) ? counted : null;
        if (root.TryGetProperty("embedding", out var vector))
        {
            answer.Set(batch.Start, vector);
            tokens ??= root.TryGetProperty("inputTextTokenCount", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var reported) ? reported : null;
        }
        else
        {
            // {"embeddings":[[…]]}, or {"embeddings":{"float":[[…]]}} when the types are named.
            if (!root.TryGetProperty("embeddings", out var vectors) || (vectors.ValueKind == JsonValueKind.Object && !vectors.TryGetProperty("float", out vectors))
                || vectors.ValueKind != JsonValueKind.Array || vectors.GetArrayLength() != batch.Count)
            {
                throw new JsonException("The answer does not have a vector for each text.");
            }

            var index = batch.Start;
            foreach (var each in vectors.EnumerateArray())
            {
                answer.Set(index++, each);
            }
        }

        answer.AddTokens(tokens, request.Texts.Skip(batch.Start).Take(batch.Count));
    }
}

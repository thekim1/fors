using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// An embeddings request in OpenAI's format, read for a provider that has another one (Amazon Bedrock, Vertex AI, the Gemini API). A parameter that would be lost
/// is refused by name, unless a request policy added it: the client could not help that.
/// </summary>
/// <param name="Texts">What is to be embedded: one text or several.</param>
/// <param name="Dimensions">The length of the vectors, or null for the model's own.</param>
/// <param name="Base64">Whether the client wants the vectors as base64, which OpenAI's SDKs ask for unless told otherwise.</param>
/// <param name="InputType">
/// What the texts are for, which some models want to know. Not a field of OpenAI's: a client may send it as <c>input_type</c>.
/// </param>
internal sealed record EmbeddingsRequest(IReadOnlyList<string> Texts, int? Dimensions, bool Base64, string? InputType)
{
    /// <param name="fromPolicy">The names of the parameters that a request policy added.</param>
    /// <param name="ignored">Gets those of them that are left out.</param>
    public static EmbeddingsRequest Read(JsonObject body, IReadOnlySet<string>? fromPolicy = null, ISet<string>? ignored = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        foreach (var (name, value) in body)
        {
            if (value is null || name is "model" or "input" or "dimensions" or "encoding_format" or "input_type" or "user")
            {
                continue;
            }

            if (fromPolicy?.Contains(name) != true)
            {
                throw RequestTranslationException.Parameter(name, $"The provider of this model does not support '{name}' in embeddings. Leave it out, or use another model.");
            }

            ignored?.Add(name);
        }

        var format = ChatFields.Text(body, "encoding_format", ChatPath.Root);
        return new EmbeddingsRequest(
            ReadTexts(body["input"]),
            ReadDimensions(body["dimensions"]),
            format switch
            {
                null or "float" => false,
                "base64" => true,
                _ => throw RequestTranslationException.Invalid("encoding_format", "must be float or base64."),
            },
            ChatFields.Text(body, "input_type", ChatPath.Root));
    }

    /// <summary>For a model that has one length only.</summary>
    public void RefuseDimensions()
    {
        if (Dimensions is not null)
        {
            throw RequestTranslationException.Parameter("dimensions", "This model gives vectors of one length only. Leave 'dimensions' out, or use another model.");
        }
    }

    private static int? ReadDimensions(JsonNode? dimensions) => dimensions switch
    {
        null => null,
        JsonValue value when value.TryGetValue<int>(out var number) && number > 0 => number,
        _ => throw RequestTranslationException.Invalid("dimensions", "must be a positive number."),
    };

    /// <summary>The most texts in one request, as OpenAI allows. Here they become several calls: a hundred or so texts each, or one each for the models that take one at a time (Titan, <c>gemini-embedding</c>).</summary>
    internal const int MaxTexts = 2048;

    private static string[] ReadTexts(JsonNode? input)
    {
        switch (input)
        {
            case null:
                throw RequestTranslationException.Invalid("input", "is missing.");
            case JsonValue value when value.TryGetValue<string>(out var text):
                return [text];
            case JsonArray { Count: 0 }:
                throw RequestTranslationException.Invalid("input", "must not be empty.");
            // Numbers are one text as tokens, however many there are: refused below for what they are. Another target may take more texts than this one.
            case JsonArray { Count: > MaxTexts } many when many[0] is JsonValue first && first.TryGetValue<string>(out _):
                throw RequestTranslationException.Content("input", $"The provider of this model takes at most {MaxTexts} texts in one request. Divide them into several requests.");
            case JsonArray items:
                var texts = new string[items.Count];
                for (var i = 0; i < items.Count; i++)
                {
                    texts[i] = items[i] switch
                    {
                        JsonValue item when item.TryGetValue<string>(out var text) => text,
                        JsonArray or JsonValue => throw RequestTranslationException.Content("input", "The provider of this model takes texts, not tokens. Send 'input' as a string or an array of strings."),
                        _ => throw RequestTranslationException.Invalid("input", "must be a string or an array of strings."),
                    };
                }

                return texts;
            default:
                throw RequestTranslationException.Invalid("input", "must be a string or an array of strings.");
        }
    }
}

/// <summary>One of the calls it takes to embed a request's texts: where its first text is, how many it has, and what is sent.</summary>
internal sealed record EmbeddingsBatch(int Start, int Count, JsonObject Body);

/// <summary>
/// Takes the vectors of one call's answer. Throws <see cref="JsonException"/> when they are not there, and
/// <see cref="RequestTranslationException"/> when they are not what the client asked for.
/// </summary>
internal delegate void EmbeddingsReader(HttpResponseMessage response, JsonElement answer, EmbeddingsBatch batch, EmbeddingsRequest request, EmbeddingsAnswer result);

/// <summary>Collects the vectors of a provider's answers, which may come from several calls, into one answer in OpenAI's format.</summary>
internal sealed class EmbeddingsAnswer(EmbeddingsRequest request, string model)
{
    /// <summary>Each vector as it goes to the client: a JSON array, or a string with base64.</summary>
    private readonly byte[]?[] _vectors = new byte[]?[request.Texts.Count];
    private long _tokens;

    /// <summary>Takes the vector of the text at <paramref name="index"/>; throws <see cref="JsonException"/> when it is not one.</summary>
    public void Set(int index, JsonElement vector)
    {
        if (vector.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("The provider's answer has no vector.");
        }

        _vectors[index] = request.Base64 ? ToBase64(vector) : JsonSerializer.SerializeToUtf8Bytes(vector);
    }

    /// <summary>Adds the tokens a call reported, or estimates them from its <paramref name="texts"/> when it reported none.</summary>
    public void AddTokens(long? reported, IEnumerable<string> texts) =>
        Interlocked.Add(ref _tokens, reported ?? texts.Sum(text => CostCalculator.EstimateTokens(text.Length)));

    public ProviderResult ToResult()
    {
        var buffer = new ArrayBufferWriter<byte>(_vectors.Sum(vector => vector?.Length ?? 0) + 256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("object"u8, "list"u8);
            writer.WriteStartArray("data"u8);
            for (var i = 0; i < _vectors.Length; i++)
            {
                if (_vectors[i] is not { } vector)
                {
                    return ProviderFailure.InvalidJson; // an answer with fewer vectors than texts
                }

                writer.WriteStartObject();
                writer.WriteString("object"u8, "embedding"u8);
                writer.WriteNumber("index"u8, i);
                writer.WritePropertyName("embedding"u8);
                writer.WriteRawValue(vector, skipInputValidation: true);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("model"u8, model);
            writer.WriteStartObject("usage"u8);
            writer.WriteNumber("prompt_tokens"u8, _tokens);
            writer.WriteNumber("total_tokens"u8, _tokens);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return new ProviderJsonResult(200, buffer.WrittenMemory, new TokenUsage(_tokens, 0, 0));
    }

    /// <summary>32-bit floats, little-endian, in a JSON string.</summary>
    private static byte[] ToBase64(JsonElement vector)
    {
        var bytes = new byte[vector.GetArrayLength() * sizeof(float)];
        var at = 0;
        foreach (var number in vector.EnumerateArray())
        {
            if (number.ValueKind != JsonValueKind.Number)
            {
                throw new JsonException("The provider's vector has something else than numbers.");
            }

            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at), number.GetSingle());
            at += sizeof(float);
        }

        return JsonSerializer.SerializeToUtf8Bytes(Convert.ToBase64String(bytes));
    }
}

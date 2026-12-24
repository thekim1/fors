using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Forward-only readers for the few fields the gateway needs from provider JSON. They replace building a full
/// <see cref="JsonNode"/> tree for every response and every streamed chunk.
/// </summary>
internal static class ProviderJson
{
    private const int MaxTrackedDepth = 8;
    private const byte Other = 0, Choices = 1, Delta = 2, Content = 3, Text = 4;

    /// <summary>
    /// Validates a complete JSON document and reads token usage from its top-level <c>usage</c> object, skipping
    /// everything else without materialising it. Throws <see cref="JsonException"/> for invalid JSON.
    /// </summary>
    public static TokenUsage ReadUsage(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        TokenUsage usage = default;
        var reported = false;
        if (!reader.Read())
        {
            throw new JsonException("Empty response body.");
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
        }
        else
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isUsage = reader.ValueTextEquals("usage"u8);
                var isMeta = !isUsage && reader.ValueTextEquals("meta"u8);
                reader.Read();
                if (isUsage && reader.TokenType == JsonTokenType.StartObject)
                {
                    if (UsageParser.TryRead(JsonNode.Parse(ref reader), out var reportedUsage))
                    {
                        (usage, reported) = (reportedUsage, true);
                    }
                }
                else if (isMeta && !reported && reader.TokenType == JsonTokenType.StartObject)
                {
                    // Cohere's rerank API reports tokens in meta.billed_units (or meta.tokens) instead of usage.
                    var meta = JsonNode.Parse(ref reader);
                    if (UsageParser.TryRead(meta?["billed_units"], out var billed) || UsageParser.TryRead(meta?["tokens"], out billed))
                    {
                        (usage, reported) = (billed, true);
                    }
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        // Anything after the root value is invalid JSON (the reader throws).
        while (reader.Read())
        {
        }

        return usage;
    }

    /// <summary>
    /// Usage of a JSON transcription: the top-level <c>usage</c> object (tokens or duration) and, for
    /// <c>verbose_json</c>, the top-level <c>duration</c> in seconds. Throws <see cref="JsonException"/> for invalid JSON.
    /// </summary>
    public static (TokenUsage Usage, bool Reported) ReadTranscriptionUsage(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        TokenUsage usage = default;
        var reported = false;
        decimal? duration = null;
        if (!reader.Read())
        {
            throw new JsonException("Empty response body.");
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
        }
        else
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isUsage = reader.ValueTextEquals("usage"u8);
                var isDuration = reader.ValueTextEquals("duration"u8);
                reader.Read();
                if (isUsage && reader.TokenType == JsonTokenType.StartObject)
                {
                    reported = UsageParser.TryRead(JsonNode.Parse(ref reader), out usage);
                }
                else if (isDuration && reader.TokenType == JsonTokenType.Number && reader.TryGetDecimal(out var seconds) && seconds > 0)
                {
                    duration = seconds;
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        while (reader.Read())
        {
        }

        if (usage.AudioSeconds == 0 && duration is { } d)
        {
            usage = usage with { AudioSeconds = d };
            reported = true;
        }

        return (usage, reported);
    }

    /// <summary>
    /// Usage of an image answer: the top-level <c>usage</c> object (token-billed models such as gpt-image-1) and the
    /// number of pictures in <c>data</c>, counted without materialising them (each may be megabytes of base64).
    /// Megapixels are billed for the pictures returned, at the answer's <c>size</c> when it has one, otherwise at the
    /// size <paramref name="request"/> asked for. Throws <see cref="JsonException"/> for invalid JSON.
    /// </summary>
    public static TokenUsage ReadImageUsage(ReadOnlySpan<byte> json, JsonObject? request = null)
    {
        var reader = new Utf8JsonReader(json);
        TokenUsage usage = default;
        var images = 0;
        string? answeredSize = null;
        if (!reader.Read())
        {
            throw new JsonException("Empty response body.");
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
        }
        else
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isUsage = reader.ValueTextEquals("usage"u8);
                var isData = reader.ValueTextEquals("data"u8);
                var isSize = reader.ValueTextEquals("size"u8);
                reader.Read();
                if (isUsage && reader.TokenType == JsonTokenType.StartObject)
                {
                    UsageParser.TryRead(JsonNode.Parse(ref reader), out usage);
                }
                else if (isData && reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        images++;
                        reader.Skip();
                    }
                }
                else if (isSize && reader.TokenType == JsonTokenType.String)
                {
                    answeredSize = reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        while (reader.Read())
        {
        }

        var requestedSize = request?["size"] is JsonValue size && size.TryGetValue<string>(out var text) ? text : null;
        var megapixels = request is null ? 0 : CostCalculator.ImageMegapixels(answeredSize ?? requestedSize, images);
        return usage with { Images = images, Megapixels = megapixels };
    }

    /// <summary>
    /// Whether an OpenAI stream chunk has a <c>"usage"</c> property with a value other than <c>null</c>. With
    /// <c>include_usage</c> set, OpenAI and Azure send <c>"usage":null</c> in every content chunk, so the mere presence of
    /// the name must not send each chunk down the full-parse path. An escaped quote inside a string value cannot form
    /// <c>"usage"</c>, so a match is always a property name.
    /// </summary>
    public static bool HasUsageValue(ReadOnlySpan<byte> json)
    {
        var rest = json;
        while (true)
        {
            var at = rest.IndexOf("\"usage\""u8);
            if (at < 0)
            {
                return false;
            }

            rest = rest[(at + 7)..].TrimStart(" \t\r\n"u8);
            if (rest.IsEmpty || rest[0] != (byte)':')
            {
                continue;
            }

            rest = rest[1..].TrimStart(" \t\r\n"u8);
            if (!rest.StartsWith("null"u8))
            {
                return true;
            }
        }
    }

    /// <summary>Characters of generated text in an OpenAI chunk: <c>choices[].delta.content</c> (chat) or a top-level <c>delta</c> string (Responses API).</summary>
    public static long OpenAIContentLength(ReadOnlySpan<byte> json) => TextLength(json, anthropic: false);

    /// <summary>Characters of generated text in an Anthropic <c>content_block_delta</c> event: <c>delta.text</c>.</summary>
    public static long AnthropicTextLength(ReadOnlySpan<byte> json) => TextLength(json, anthropic: true);

    /// <summary>Length in UTF-16 chars (as <see cref="string.Length"/> of the decoded value); 0 for invalid JSON.</summary>
    private static long TextLength(ReadOnlySpan<byte> json, bool anthropic)
    {
        Span<byte> names = stackalloc byte[MaxTrackedDepth + 1];
        Span<char> unescaped = stackalloc char[256];
        long length = 0;
        try
        {
            var reader = new Utf8JsonReader(json);
            while (reader.Read())
            {
                var depth = reader.CurrentDepth;
                if (depth >= MaxTrackedDepth)
                {
                    continue;
                }

                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        names[depth] = reader.ValueTextEquals("choices"u8) ? Choices
                            : reader.ValueTextEquals("delta"u8) ? Delta
                            : reader.ValueTextEquals("content"u8) ? Content
                            : reader.ValueTextEquals("text"u8) ? Text
                            : Other;
                        break;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        names[depth + 1] = Other; // array elements have no property name
                        break;
                    case JsonTokenType.String when anthropic
                        ? depth == 2 && names[1] == Delta && names[2] == Text
                        : (depth == 4 && names[1] == Choices && names[3] == Delta && names[4] == Content) || (depth == 1 && names[1] == Delta):
                        length += !reader.ValueIsEscaped ? Encoding.UTF8.GetCharCount(reader.ValueSpan)
                            : reader.ValueSpan.Length <= unescaped.Length ? reader.CopyString(unescaped)
                            : reader.GetString()!.Length;
                        break;
                }
            }

            return length;
        }
        catch (JsonException)
        {
            return 0;
        }
        catch (InvalidOperationException)
        {
            return length; // half of an escaped emoji (\ud83d): the event is passed on all the same
        }
    }

    /// <summary>
    /// Reads the whole response body into a rented array, which the caller returns to <see cref="ArrayPool{T}.Shared"/>. Null when it is
    /// larger than <paramref name="maxBytes"/>.
    /// </summary>
    public static async Task<(byte[] Buffer, int Length)?> ReadBodyAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        var expected = content.Headers.ContentLength;
        if (expected > maxBytes)
        {
            return null;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(expected is > 0 and var n ? (int)n + 1 : 16 * 1024);
        var length = 0;
        var tooLarge = false;
        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancellationToken);
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
                if (length > maxBytes)
                {
                    tooLarge = true;
                    break;
                }

                if (length == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(buffer.Length * 2L, maxBytes + 1L));
                    buffer.AsSpan(0, length).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }

        if (tooLarge)
        {
            ArrayPool<byte>.Shared.Return(buffer);
            return null;
        }

        return (buffer, length);
    }
}

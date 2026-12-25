using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>Stateful translator of ConverseStream events into OpenAI chat.completion.chunk events.</summary>
internal sealed class ConverseStreamTranslator(UsageAccumulator usage, bool includeUsage, string id, string model, long created)
{
    private readonly Dictionary<int, int> _toolIndexByBlock = [];
    private readonly ChatChunkWriter _chunks = new(created) { Id = id, Model = model };

    public IEnumerable<SseEvent> Translate(SseEvent evt)
    {
        switch (evt.EventName)
        {
            case "contentBlockDelta":
                return Delta(evt.Utf8.Span) is { } chunk ? [chunk] : [];
            case "messageStart":
                return [_chunks.Role()];
            case "contentBlockStart":
                return ToolCall(evt) is { } call ? [call] : [];
            case "messageStop":
                return [_chunks.Finish(ConverseAnswer.FinishReason(Parse(evt)?["stopReason"] is JsonValue reason && reason.TryGetValue<string>(out var text) ? text : null))];
            case "metadata": // the last event
                if (Parse(evt)?["usage"] is not JsonObject reported)
                {
                    return [Done];
                }

                var total = ConverseAnswer.ReadUsage(reported);
                UsageParser.Apply(usage, total);
                return includeUsage ? [_chunks.Usage(total), Done] : [Done];
            case "error":
                return [new SseEvent(null, Anthropic.AnthropicTranslator.ToOpenAIError(evt.Data)), Done];
            default:
                return [];
        }
    }

    private static SseEvent Done => new(null, SseEvent.Done);

    private SseEvent? ToolCall(SseEvent evt)
    {
        var data = Parse(evt);
        if (data?["start"]?["toolUse"] is not JsonObject call)
        {
            return null;
        }

        var index = _toolIndexByBlock.Count;
        _toolIndexByBlock[(int)UsageParser.Long(data["contentBlockIndex"])] = index;
        return _chunks.ToolCall(index, call["toolUseId"]?.GetValue<string>(), call["name"]?.GetValue<string>());
    }

    /// <summary>
    /// <c>{"contentBlockIndex":0,"delta":{"text":"…"}}</c> or <c>…{"toolUse":{"input":"…"}}</c>, copied as UTF-8 without a JSON tree. A delta of
    /// another kind (reasoning, citations) gives no chunk.
    /// </summary>
    private SseEvent? Delta(ReadOnlySpan<byte> data)
    {
        byte[]? rented = null;
        try
        {
            var reader = new Utf8JsonReader(data);
            var block = 0;
            var isTool = false;
            var found = false;
            scoped ReadOnlySpan<byte> value = default;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                var depth = reader.CurrentDepth;
                if (depth == 1 && reader.ValueTextEquals("contentBlockIndex"u8))
                {
                    reader.Read();
                    reader.TryGetInt32(out block);
                }
                else if ((depth == 2 && reader.ValueTextEquals("text"u8)) || (depth == 3 && reader.ValueTextEquals("input"u8)))
                {
                    if (reader.Read() && reader.TokenType == JsonTokenType.String && !found)
                    {
                        (found, isTool) = (true, depth == 3);
                        value = Value(ref reader, ref rented);
                    }
                }
                else if (!(depth == 1 && reader.ValueTextEquals("delta"u8)) && !(depth == 2 && reader.ValueTextEquals("toolUse"u8)))
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (!found)
            {
                return null;
            }

            if (isTool)
            {
                return _toolIndexByBlock.TryGetValue(block, out var tool) ? _chunks.ToolArguments(tool, value) : null;
            }

            usage.OutputCharacters += Encoding.UTF8.GetCharCount(value);
            return _chunks.Text(value);
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static ReadOnlySpan<byte> Value(ref Utf8JsonReader reader, ref byte[]? rented)
    {
        if (!reader.ValueIsEscaped)
        {
            return reader.ValueSpan;
        }

        rented = ArrayPool<byte>.Shared.Rent(reader.ValueSpan.Length);
        return rented.AsSpan(0, reader.CopyString(rented));
    }

    private static JsonObject? Parse(SseEvent evt)
    {
        try
        {
            return JsonNode.Parse(evt.Utf8.Span) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

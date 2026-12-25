using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>Stateful translator of Anthropic streaming events into OpenAI chat.completion.chunk events.</summary>
public sealed class AnthropicStreamTranslator(UsageAccumulator usage, bool includeUsage, long created)
{
    private const byte DeltaOther = 0, DeltaText = 1, DeltaToolJson = 2;

    private readonly Dictionary<int, int> _toolIndexByBlock = [];
    private readonly ChatChunkWriter _chunks = new(created);
    private long _inputTokens;
    private long _cachedTokens;
    private long _cacheWriteTokens;
    private long _outputTokens;

    /// <summary>
    /// One Anthropic event in, the OpenAI chunks it becomes out. The events of a stream's body (text and tool-argument
    /// deltas, pings, block ends) take a fast path that reads and writes UTF-8 directly; the few others build JSON trees.
    /// </summary>
    public IEnumerable<SseEvent> Translate(SseEvent evt)
    {
        switch (evt.EventName)
        {
            case "ping" or "content_block_stop":
                return [];
            case "content_block_delta" when TryTranslateDelta(evt.Utf8.Span, out var chunk):
                return chunk is { } c ? [c] : [];
            default:
                return TranslateEvent(evt);
        }
    }

    /// <summary>
    /// A <c>content_block_delta</c> without a JSON tree: the delta's text or partial tool arguments are copied as UTF-8
    /// into a reused writer. False when the event is not shaped as expected (the general path then handles it); a delta
    /// of another kind (thinking, citations) gives no chunk.
    /// </summary>
    private bool TryTranslateDelta(ReadOnlySpan<byte> data, out SseEvent? chunk)
    {
        chunk = null;
        byte[]? rentedValue = null;
        try
        {
            var reader = new Utf8JsonReader(data);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            var index = -1;
            var kind = DeltaOther;
            scoped ReadOnlySpan<byte> value = default;
            var hasValue = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("index"u8))
                {
                    if (!reader.Read() || !reader.TryGetInt32(out index))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("delta"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                    {
                        return false;
                    }

                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        if (reader.ValueTextEquals("type"u8))
                        {
                            reader.Read();
                            kind = reader.ValueTextEquals("text_delta"u8) ? DeltaText
                                : reader.ValueTextEquals("input_json_delta"u8) ? DeltaToolJson
                                : DeltaOther;
                        }
                        else if (reader.ValueTextEquals("text"u8) || reader.ValueTextEquals("partial_json"u8))
                        {
                            if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                            {
                                return false;
                            }

                            if (reader.ValueIsEscaped)
                            {
                                rentedValue = ArrayPool<byte>.Shared.Rent(reader.ValueSpan.Length);
                                value = rentedValue.AsSpan(0, reader.CopyString(rentedValue));
                            }
                            else
                            {
                                value = reader.ValueSpan;
                            }

                            hasValue = true;
                        }
                        else
                        {
                            reader.Read();
                            reader.Skip();
                        }
                    }
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (kind == DeltaText && hasValue)
            {
                usage.OutputCharacters += Encoding.UTF8.GetCharCount(value);
                chunk = _chunks.Text(value);
            }
            else if (kind == DeltaToolJson && hasValue && _toolIndexByBlock.TryGetValue(index, out var toolIndex))
            {
                chunk = _chunks.ToolArguments(toolIndex, value);
            }

            return true;
        }
        catch (JsonException)
        {
            return true; // invalid JSON gives no chunk, as on the general path
        }
        finally
        {
            if (rentedValue is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedValue);
            }
        }
    }

    private IEnumerable<SseEvent> TranslateEvent(SseEvent evt)
    {
        JsonObject? data;
        try
        {
            data = JsonNode.Parse(evt.Utf8.Span) as JsonObject;
        }
        catch (JsonException)
        {
            yield break;
        }

        if (data is null)
        {
            yield break;
        }

        var type = data["type"]?.GetValue<string>() ?? evt.EventName;
        switch (type)
        {
            case "message_start":
                var message = data["message"];
                _chunks.Id = "chatcmpl-" + message?["id"]?.GetValue<string>();
                _chunks.Model = message?["model"]?.GetValue<string>();
                if (UsageParser.TryRead(message?["usage"], out var startUsage))
                {
                    _inputTokens = startUsage.InputTokens;
                    _cachedTokens = startUsage.CachedInputTokens;
                    _cacheWriteTokens = startUsage.CacheWriteInputTokens;
                    _outputTokens = startUsage.OutputTokens;
                    Update();
                }

                yield return _chunks.Role();
                break;

            case "content_block_start":
                if (data["content_block"] is JsonObject block && block["type"]?.GetValue<string>() == "tool_use")
                {
                    var blockIndex = (int)UsageParser.Long(data["index"]);
                    var toolIndex = _toolIndexByBlock.Count;
                    _toolIndexByBlock[blockIndex] = toolIndex;
                    yield return _chunks.ToolCall(toolIndex, block["id"]?.GetValue<string>(), block["name"]?.GetValue<string>());
                }

                break;

            case "content_block_delta":
                var delta = data["delta"];
                switch (delta?["type"]?.GetValue<string>())
                {
                    case "text_delta":
                        var text = delta["text"]?.GetValue<string>() ?? string.Empty;
                        usage.OutputCharacters += text.Length;
                        yield return _chunks.Text(Encoding.UTF8.GetBytes(text)).Detached();
                        break;
                    case "input_json_delta":
                        var idx = (int)UsageParser.Long(data["index"]);
                        if (_toolIndexByBlock.TryGetValue(idx, out var ti))
                        {
                            yield return _chunks.ToolArguments(ti, Encoding.UTF8.GetBytes(delta["partial_json"]?.GetValue<string>() ?? string.Empty)).Detached();
                        }

                        break;
                }

                break;

            case "message_delta":
                if (data["usage"]?["output_tokens"] is { } outTokens)
                {
                    _outputTokens = UsageParser.Long(outTokens);
                    usage.ReasoningTokens = UsageParser.Reasoning(data["usage"]?["output_tokens_details"]);
                    Update();
                }

                var stop = AnthropicTranslator.MapStopReason(data["delta"]?["stop_reason"]?.GetValue<string>());
                if (stop is not null)
                {
                    yield return _chunks.Finish(stop);
                }

                break;

            case "message_stop":
                if (includeUsage)
                {
                    yield return _chunks.Usage(new Domain.Usage.TokenUsage(_inputTokens, _cachedTokens, _outputTokens));
                }

                yield return new SseEvent(null, SseEvent.Done);
                break;

            case "error":
                yield return new SseEvent(null, AnthropicTranslator.ToOpenAIError(evt.Data));
                yield return new SseEvent(null, SseEvent.Done);
                break;
        }
    }

    private void Update()
    {
        usage.InputTokens = _inputTokens;
        usage.CachedInputTokens = _cachedTokens;
        usage.CacheWriteInputTokens = _cacheWriteTokens;
        usage.OutputTokens = _outputTokens;
        usage.Reported = true;
    }
}

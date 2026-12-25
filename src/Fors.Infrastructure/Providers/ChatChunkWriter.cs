using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Writes the <c>chat.completion.chunk</c> events of a stream that is translated from another format. The chunks with text and tool
/// arguments, nearly all of a stream, are written as UTF-8 into one reused buffer: each is valid until the next one is written.
/// </summary>
internal sealed class ChatChunkWriter(long created)
{
    private readonly ArrayBufferWriter<byte> _buffer = new(512);
    private Utf8JsonWriter? _writer;

    public string Id { get; set; } = "chatcmpl-stream";

    public string? Model { get; set; }

    /// <summary>The first chunk, which says who answers.</summary>
    public SseEvent Role() => Chunk(new JsonObject { ["role"] = "assistant", ["content"] = string.Empty });

    public SseEvent Text(ReadOnlySpan<byte> text)
    {
        var writer = Begin();
        writer.WriteString("content"u8, text);
        return End(writer);
    }

    public SseEvent ToolCall(int index, string? id, string? name) => Chunk(new JsonObject
    {
        ["tool_calls"] = new JsonArray(new JsonObject
        {
            ["index"] = index,
            ["id"] = id,
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = name, ["arguments"] = string.Empty },
        }),
    });

    /// <summary>The next piece of a tool call's arguments, which are JSON written as a string.</summary>
    public SseEvent ToolArguments(int index, ReadOnlySpan<byte> arguments)
    {
        var writer = Begin();
        writer.WriteStartArray("tool_calls"u8);
        writer.WriteStartObject();
        writer.WriteNumber("index"u8, index);
        writer.WriteStartObject("function"u8);
        writer.WriteString("arguments"u8, arguments);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndArray();
        return End(writer);
    }

    public SseEvent Finish(string reason) => Chunk(new JsonObject(), reason);

    /// <summary>The chunk without choices that a client gets when it asks for <c>include_usage</c>.</summary>
    public SseEvent Usage(TokenUsage usage) => new(null, new JsonObject
    {
        ["id"] = Id,
        ["object"] = "chat.completion.chunk",
        ["created"] = created,
        ["model"] = Model,
        ["choices"] = new JsonArray(),
        ["usage"] = ChatCompletionUsage.ToJson(usage),
    }.ToJsonString());

    private SseEvent Chunk(JsonObject delta, string? finishReason = null) => new(null, new JsonObject
    {
        ["id"] = Id,
        ["object"] = "chat.completion.chunk",
        ["created"] = created,
        ["model"] = Model,
        ["choices"] = new JsonArray(new JsonObject
        {
            ["index"] = 0,
            ["delta"] = delta,
            ["finish_reason"] = finishReason,
        }),
    }.ToJsonString());

    /// <summary>Starts a chunk in the reused buffer, up to the open <c>delta</c> object (same fields as <see cref="Chunk"/>).</summary>
    private Utf8JsonWriter Begin()
    {
        _buffer.ResetWrittenCount();
        var writer = _writer ??= new Utf8JsonWriter(_buffer);
        writer.Reset(_buffer);
        writer.WriteStartObject();
        writer.WriteString("id"u8, Id);
        writer.WriteString("object"u8, "chat.completion.chunk"u8);
        writer.WriteNumber("created"u8, created);
        if (Model is null)
        {
            writer.WriteNull("model"u8);
        }
        else
        {
            writer.WriteString("model"u8, Model);
        }

        writer.WriteStartArray("choices"u8);
        writer.WriteStartObject();
        writer.WriteNumber("index"u8, 0);
        writer.WriteStartObject("delta"u8);
        return writer;
    }

    private SseEvent End(Utf8JsonWriter writer)
    {
        writer.WriteEndObject(); // delta
        writer.WriteNull("finish_reason"u8);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return new SseEvent(null, _buffer.WrittenMemory);
    }
}

/// <summary>Usage in the format of Chat Completions.</summary>
internal static class ChatCompletionUsage
{
    public static JsonObject ToJson(TokenUsage usage) => new()
    {
        ["prompt_tokens"] = usage.InputTokens,
        ["completion_tokens"] = usage.OutputTokens,
        ["total_tokens"] = usage.InputTokens + usage.OutputTokens,
        ["prompt_tokens_details"] = new JsonObject { ["cached_tokens"] = usage.CachedInputTokens },
    };
}

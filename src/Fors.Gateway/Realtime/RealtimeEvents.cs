using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Usage;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Realtime;

/// <summary>Client events the gateway looks into; everything else is passed on untouched.</summary>
public enum RealtimeClientEvent
{
    Other = 0,

    /// <summary><c>input_audio_buffer.append</c> (sessions) or <c>session.input_audio_buffer.append</c> (translations).</summary>
    AudioAppend = 1,

    /// <summary><c>session.update</c> or <c>transcription_session.update</c>: model names are rewritten here.</summary>
    SessionUpdate = 2,

    /// <summary><c>conversation.item.create</c>: may carry text (PII guard) and audio (metering).</summary>
    ConversationItemCreate = 3,

    /// <summary><c>response.create</c>: may carry instructions and input.</summary>
    ResponseCreate = 4,
}

/// <summary>Server events the gateway looks into.</summary>
public enum RealtimeServerEvent
{
    Other = 0,

    /// <summary>Spoken output; by far the largest and most frequent event, passed on without further reading.</summary>
    AudioDelta = 1,

    /// <summary><c>session.created</c> / <c>session.updated</c>: tells the input audio format, used for metering.</summary>
    SessionState = 2,

    /// <summary><c>conversation.item.input_audio_transcription.completed</c>: usage of the input transcription model.</summary>
    InputTranscriptionCompleted = 3,

    /// <summary>GDM/vLLM <c>transcription.done</c>: the final transcript and the audio duration to bill.</summary>
    TranscriptionDone = 4,
}

/// <summary>Forward-only reading of the top-level <c>type</c> (and audio length) of realtime events, without building a tree.</summary>
public static class RealtimeEvents
{
    /// <summary>The event kind and, for audio appends, the number of audio bytes in its base64 <c>audio</c> field.</summary>
    public static (RealtimeClientEvent Kind, long AudioBytes) InspectClient(ReadOnlySpan<byte> json)
    {
        var kind = RealtimeClientEvent.Other;
        long audio = 0;
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return default;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isType = reader.ValueTextEquals("type"u8);
                var isAudio = !isType && reader.ValueTextEquals("audio"u8);
                reader.Read();
                if (isType && reader.TokenType == JsonTokenType.String)
                {
                    kind = reader.ValueTextEquals("input_audio_buffer.append"u8) || reader.ValueTextEquals("session.input_audio_buffer.append"u8) ? RealtimeClientEvent.AudioAppend
                        : reader.ValueTextEquals("session.update"u8) || reader.ValueTextEquals("transcription_session.update"u8) ? RealtimeClientEvent.SessionUpdate
                        : reader.ValueTextEquals("conversation.item.create"u8) ? RealtimeClientEvent.ConversationItemCreate
                        : reader.ValueTextEquals("response.create"u8) ? RealtimeClientEvent.ResponseCreate
                        : RealtimeClientEvent.Other;
                }
                else if (isAudio && reader.TokenType == JsonTokenType.String)
                {
                    audio = reader.ValueIsEscaped ? Base64Bytes(reader.GetString()!) : Base64Bytes(reader.ValueSpan);
                }
                else
                {
                    reader.Skip();
                }
            }
        }
        catch (JsonException)
        {
            // Not ours to judge: the provider rejects malformed events (and does not bill them).
            return default;
        }

        return (kind, kind == RealtimeClientEvent.AudioAppend ? audio : 0);
    }

    public static RealtimeServerEvent InspectServer(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return RealtimeServerEvent.Other;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isType = reader.ValueTextEquals("type"u8);
                reader.Read();
                if (isType && reader.TokenType == JsonTokenType.String)
                {
                    return reader.ValueTextEquals("response.output_audio.delta"u8) || reader.ValueTextEquals("response.audio.delta"u8) || reader.ValueTextEquals("session.output_audio.delta"u8)
                        ? RealtimeServerEvent.AudioDelta
                        : reader.ValueTextEquals("session.created"u8) || reader.ValueTextEquals("session.updated"u8)
                          || reader.ValueTextEquals("transcription_session.created"u8) || reader.ValueTextEquals("transcription_session.updated"u8)
                            ? RealtimeServerEvent.SessionState
                            : reader.ValueTextEquals("conversation.item.input_audio_transcription.completed"u8)
                                ? RealtimeServerEvent.InputTranscriptionCompleted
                                : reader.ValueTextEquals("transcription.done"u8)
                                    ? RealtimeServerEvent.TranscriptionDone
                                    : RealtimeServerEvent.Other;
                }

                reader.Skip();
            }
        }
        catch (JsonException)
        {
        }

        return RealtimeServerEvent.Other;
    }

    /// <summary>
    /// Bytes of input audio per second for the session's input format: <c>audio/pcm</c> (16-bit) at its rate, G.711
    /// (<c>audio/pcmu</c>, <c>audio/pcma</c>, <c>g711_ulaw</c>, <c>g711_alaw</c>) at 8 kHz. Null when the session does not say.
    /// </summary>
    public static int? InputBytesPerSecond(JsonObject? session)
    {
        if (session?["audio"]?["input"]?["format"] is JsonObject format)
        {
            var type = format["type"] is JsonValue t && t.TryGetValue<string>(out var s) ? s : null;
            var rate = format["rate"] is JsonValue r && r.TryGetValue<int>(out var n) && n is > 0 and <= 384_000 ? n : 24_000;
            return type is "audio/pcmu" or "audio/pcma" ? 8_000 : rate * 2;
        }

        return session?["input_audio_format"] is JsonValue legacy && legacy.TryGetValue<string>(out var name)
            ? name.StartsWith("g711", StringComparison.Ordinal) ? 8_000 : 48_000
            : null;
    }

    /// <summary>Usage carried by a server event: top-level <c>usage</c> (transcriptions) or <c>response.usage</c> (<c>response.done</c>).</summary>
    public static bool TryReadUsage(JsonObject evt, out TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(evt);
        // GDM/vLLM's final transcription event carries the billed audio length at the top level.
        if (evt["audio_seconds"] is JsonValue seconds && seconds.TryGetValue<decimal>(out var s))
        {
            usage = new TokenUsage(0, 0, 0, Math.Max(s, 0));
            return true;
        }

        return UsageParser.TryRead(evt["usage"], out usage) || UsageParser.TryRead(evt["response"]?["usage"], out usage);
    }

    /// <summary>
    /// An OpenAI-style <c>error</c> server event, so clients handle gateway refusals like provider errors (the code and message of
    /// <paramref name="error"/>; the status does not apply to an event).
    /// </summary>
    public static byte[] Error(GatewayError error, string? clientEventId, string type = "invalid_request_error")
    {
        ArgumentNullException.ThrowIfNull(error);
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject
        {
            ["type"] = "error",
            ["event_id"] = "event_fors_" + Guid.CreateVersion7().ToString("N"),
            ["error"] = new JsonObject
            {
                ["type"] = type,
                ["code"] = error.Code,
                ["message"] = error.Message,
                ["param"] = null,
                ["event_id"] = clientEventId,
            },
        });
    }

    /// <summary>A GDM/vLLM-style error event: <c>{ "type":"error", "code":"…", "error":"…" }</c>.</summary>
    public static byte[] VllmError(GatewayError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["type"] = "error", ["code"] = error.Code, ["error"] = error.Message });
    }

    internal static long Base64Bytes(ReadOnlySpan<byte> base64)
    {
        var padding = base64.Length > 0 && base64[^1] == '=' ? base64.Length > 1 && base64[^2] == '=' ? 2 : 1 : 0;
        return Math.Max(0, base64.Length * 3L / 4 - padding);
    }

    internal static long Base64Bytes(string base64)
    {
        var padding = base64.EndsWith("==", StringComparison.Ordinal) ? 2 : base64.EndsWith('=') ? 1 : 0;
        return Math.Max(0, base64.Length * 3L / 4 - padding);
    }
}

using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// AWS's binary stream encoding (<c>application/vnd.amazon.eventstream</c>), read into the same events as server-sent ones. A
/// message is its length, the length of its headers, a checksum of those two, the headers, the payload and a checksum of
/// everything before it. The header <c>:event-type</c> names the event. An exception becomes an <c>error</c> event in
/// Anthropic's and OpenAI's shape, so a stream that fails is treated like any other provider's.
/// </summary>
public static class AwsEventReader
{
    /// <summary>The two lengths and their checksum.</summary>
    private const int PreludeLength = 12;
    private const int ChecksumLength = 4;

    /// <summary>The encoding's own limit is 16 MB of payload and 128 KB of headers.</summary>
    private const int MaxMessageLength = (16 * 1024 * 1024) + (128 * 1024) + PreludeLength + ChecksumLength;

    /// <summary>The names in a stream, so that none is decoded again for every event.</summary>
    private static readonly (byte[] Utf8, string Name)[] KnownNames =
    [
        .. new[]
        {
            "contentBlockDelta", "contentBlockStart", "contentBlockStop", "messageStart", "messageStop", "metadata", "chunk",
            "content_block_delta", "content_block_start", "content_block_stop", "message_start", "message_delta", "message_stop", "ping", "error",
        }.Select(name => (Encoding.UTF8.GetBytes(name), name)),
    ];

    private static readonly uint[] ChecksumTable = CreateChecksumTable();

    /// <summary>The events as Bedrock sends them: the name is the event type, the data its JSON payload.</summary>
    public static IAsyncEnumerable<SseEvent> ReadAsync(Stream stream, CancellationToken cancellationToken, StreamIdleWatch? idle = null) =>
        ReadAsync(stream, modelEvents: false, idle, cancellationToken);

    /// <summary>
    /// The events of the model inside the stream: each <c>chunk</c> holds one as base64 (<c>{"bytes":"…"}</c>), and is named by
    /// the event's own <c>type</c>, as Anthropic's server-sent events are.
    /// </summary>
    public static IAsyncEnumerable<SseEvent> ReadModelEventsAsync(Stream stream, CancellationToken cancellationToken, StreamIdleWatch? idle = null) =>
        ReadAsync(stream, modelEvents: true, idle, cancellationToken);

    private static async IAsyncEnumerable<SseEvent> ReadAsync(Stream stream, bool modelEvents, StreamIdleWatch? idle, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await using var owned = stream;
        var parser = new Parser(modelEvents);
        try
        {
            while (true)
            {
                while (parser.TryRead(out var evt))
                {
                    yield return evt;
                }

                var reading = stream.ReadAsync(parser.Free(), cancellationToken);
                if (!reading.IsCompleted)
                {
                    idle?.Waiting();
                }

                var read = await reading;
                idle?.Arrived();
                if (read == 0)
                {
                    break;
                }

                parser.Received(read);
            }

            if (parser.HasRest)
            {
                throw new InvalidDataException("The provider's event stream ended in the middle of an event.");
            }
        }
        finally
        {
            parser.Return();
        }
    }

    /// <summary>The checksum of the encoding: CRC-32 as in zlib and PNG.</summary>
    internal static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc = ChecksumTable[(byte)(crc ^ b)] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] CreateChecksumTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320 : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }

    private static string NameOf(ReadOnlySpan<byte> utf8)
    {
        foreach (var (known, name) in KnownNames)
        {
            if (utf8.SequenceEqual(known))
            {
                return name;
            }
        }

        return Encoding.UTF8.GetString(utf8);
    }

    /// <summary>Finds the messages in a pooled buffer, which grows to the largest one and is moved only when more is read.</summary>
    private sealed class Parser(bool modelEvents)
    {
        private byte[] _buffer = ArrayPool<byte>.Shared.Rent(4096);
        private int _start, _end;

        /// <summary>The total length of the message at <see cref="_start"/> once its first bytes are here; 0 before.</summary>
        private int _total;

        /// <summary>The model's event decoded from a chunk; reused, as an event is valid until the next one.</summary>
        private byte[] _decoded = [];

        public bool HasRest => _end > _start;

        public bool TryRead(out SseEvent evt)
        {
            while (true)
            {
                evt = default;
                if (_total == 0 && !ReadPrelude())
                {
                    return false;
                }

                if (_end - _start < _total)
                {
                    return false;
                }

                var message = _buffer.AsMemory(_start, _total);
                var checksum = BinaryPrimitives.ReadUInt32BigEndian(message.Span[^ChecksumLength..]);
                if (Checksum(message.Span[..^ChecksumLength]) != checksum)
                {
                    throw Damaged();
                }

                _start += _total;
                _total = 0;
                if (Event(message) is { } found)
                {
                    evt = found;
                    return true;
                }
            }
        }

        /// <summary>Room for more bytes. Invalidates the events read so far.</summary>
        public Memory<byte> Free()
        {
            if (_start > 0)
            {
                _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
                _end -= _start;
                _start = 0;
            }

            if (_end == _buffer.Length || _total > _buffer.Length)
            {
                var larger = ArrayPool<byte>.Shared.Rent(Math.Max(_buffer.Length * 2, _total));
                _buffer.AsSpan(0, _end).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = larger;
            }

            return _buffer.AsMemory(_end);
        }

        public void Received(int count) => _end += count;

        public void Return()
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
            if (_decoded.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(_decoded);
                _decoded = [];
            }
        }

        /// <summary>
        /// The length of the next message, once its prelude is here. Its checksum is what tells an event stream from anything
        /// else (a proxy's error page), whose first bytes would be taken for an enormous length.
        /// </summary>
        private bool ReadPrelude()
        {
            var prelude = _buffer.AsSpan(_start, _end - _start);
            if (prelude.Length < PreludeLength)
            {
                return false;
            }

            var total = BinaryPrimitives.ReadUInt32BigEndian(prelude);
            var headers = BinaryPrimitives.ReadUInt32BigEndian(prelude[4..]);
            if (Checksum(prelude[..8]) != BinaryPrimitives.ReadUInt32BigEndian(prelude[8..]) || total > MaxMessageLength || headers > total ||
                total - headers < PreludeLength + ChecksumLength)
            {
                throw Damaged();
            }

            _total = (int)total;
            return true;
        }

        /// <summary>The event of a whole message; null for a message without a type, which says nothing.</summary>
        private SseEvent? Event(ReadOnlyMemory<byte> message)
        {
            var headersLength = (int)BinaryPrimitives.ReadUInt32BigEndian(message.Span[4..]);
            var headers = message.Span.Slice(PreludeLength, headersLength);
            var payload = message[(PreludeLength + headersLength)..^ChecksumLength];
            Range kindAt = default, nameAt = default, exceptionAt = default, codeAt = default, textAt = default;
            for (var at = 0; at < headers.Length;)
            {
                var (header, value) = ReadHeader(headers, ref at);
                switch (headers[header])
                {
                    case var text when text.SequenceEqual(":message-type"u8):
                        kindAt = value;
                        break;
                    case var text when text.SequenceEqual(":event-type"u8):
                        nameAt = value;
                        break;
                    case var text when text.SequenceEqual(":exception-type"u8):
                        exceptionAt = value;
                        break;
                    case var text when text.SequenceEqual(":error-code"u8):
                        codeAt = value;
                        break;
                    case var text when text.SequenceEqual(":error-message"u8):
                        textAt = value;
                        break;
                }
            }

            var kind = headers[kindAt];
            var name = headers[nameAt];
            if (kind.SequenceEqual("exception"u8) || kind.SequenceEqual("error"u8))
            {
                return Failure(headers[exceptionAt.Equals(default) ? codeAt : exceptionAt], payload.Span, headers[textAt]);
            }

            if (name.IsEmpty)
            {
                return null;
            }

            return modelEvents && name.SequenceEqual("chunk"u8) ? ModelEvent(payload.Span) : new SseEvent(NameOf(name), payload);
        }

        /// <summary>Where the next header's name and value are; nowhere (an empty range) for a value that is not text.</summary>
        private static (Range Name, Range Value) ReadHeader(ReadOnlySpan<byte> headers, ref int at)
        {
            var name = Take(headers, ref at, headers[Take(headers, ref at, 1)][0]);
            var type = headers[Take(headers, ref at, 1)][0];
            var length = type switch
            {
                0 or 1 => 0, // true and false
                2 => 1,
                3 => 2,
                4 => 4,
                5 or 8 => 8, // a 64-bit number, a time
                6 or 7 => BinaryPrimitives.ReadUInt16BigEndian(headers[Take(headers, ref at, 2)]), // bytes, a string
                9 => 16,
                _ => throw Damaged(),
            };
            var value = Take(headers, ref at, length);
            return (name, type == 7 ? value : default);
        }

        private static Range Take(ReadOnlySpan<byte> bytes, ref int at, int count)
        {
            if (count > bytes.Length - at)
            {
                throw Damaged();
            }

            var start = at;
            at += count;
            return start..at;
        }

        /// <summary>The model's event inside a chunk's <c>bytes</c>, in a buffer that is reused for the next.</summary>
        private SseEvent ModelEvent(ReadOnlySpan<byte> payload)
        {
            var reader = new Utf8JsonReader(payload);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
                {
                    continue;
                }

                var isBytes = reader.ValueTextEquals("bytes"u8);
                reader.Read();
                if (!isBytes || reader.TokenType != JsonTokenType.String)
                {
                    reader.Skip();
                    continue;
                }

                // Base64 needs no JSON escapes, but a slash may be written as \/.
                var encoded = reader.ValueIsEscaped ? Encoding.UTF8.GetBytes(reader.GetString()!) : reader.ValueSpan;
                var needed = Base64.GetMaxDecodedFromUtf8Length(encoded.Length);
                if (_decoded.Length < needed)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(needed);
                    if (_decoded.Length > 0)
                    {
                        ArrayPool<byte>.Shared.Return(_decoded);
                    }

                    _decoded = larger;
                }

                if (Base64.DecodeFromUtf8(encoded, _decoded, out _, out var written) != OperationStatus.Done)
                {
                    throw Damaged();
                }

                return new SseEvent(TypeOf(_decoded.AsSpan(0, written)), _decoded.AsMemory(0, written));
            }

            throw Damaged();
        }

        /// <summary>The <c>type</c> of a model's event, which Anthropic writes first; null when it has none.</summary>
        private static string? TypeOf(ReadOnlySpan<byte> json)
        {
            var reader = new Utf8JsonReader(json);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
                {
                    continue;
                }

                var isType = reader.ValueTextEquals("type"u8);
                reader.Read();
                if (isType && reader.TokenType == JsonTokenType.String && !reader.ValueIsEscaped)
                {
                    return NameOf(reader.ValueSpan);
                }

                reader.Skip();
            }

            return null;
        }

        private static SseEvent Failure(ReadOnlySpan<byte> exception, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> text)
        {
            var name = Encoding.UTF8.GetString(exception);
            var message = text.IsEmpty ? AwsErrors.Message(payload) : Encoding.UTF8.GetString(text);
            var error = new JsonObject
            {
                ["type"] = "error",
                ["error"] = new JsonObject { ["type"] = AwsErrors.StreamErrorType(name), ["message"] = message ?? AwsErrors.DefaultMessage },
            };
            return new SseEvent("error", error.ToJsonString());
        }

        private static InvalidDataException Damaged() => new("The provider's event stream is damaged.");
    }
}

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// One server-sent event, its data as UTF-8 the way providers send it and clients get it, so an event that is passed on is never
/// decoded. An event of a stream reads from the stream's buffer: it is valid until the next event is read
/// (<see cref="Detached"/> keeps one longer).
/// </summary>
/// <param name="EventName">The <c>event</c> field, or null.</param>
/// <param name="Utf8">The <c>data</c> field; several data lines are joined with <c>\n</c>.</param>
public readonly record struct SseEvent(string? EventName, ReadOnlyMemory<byte> Utf8)
{
    public const string Done = "[DONE]";

    public SseEvent(string? eventName, string data)
        : this(eventName, Encoding.UTF8.GetBytes(data))
    {
    }

    /// <summary>The data as text, decoded on each call.</summary>
    public string Data => Encoding.UTF8.GetString(Utf8.Span);

    /// <summary>The marker that ends an OpenAI-style stream.</summary>
    public bool IsDone => Utf8.Span.SequenceEqual("[DONE]"u8);

    /// <summary>A copy that does not depend on the stream's buffer.</summary>
    public SseEvent Detached() => this with { Utf8 = Utf8.ToArray() };

    public bool Equals(SseEvent other) => EventName == other.EventName && Utf8.Span.SequenceEqual(other.Utf8.Span);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(EventName, StringComparer.Ordinal);
        hash.AddBytes(Utf8.Span);
        return hash.ToHashCode();
    }

    public override string ToString() => Format();

    public string Format()
    {
        var buffer = new ArrayBufferWriter<byte>();
        WriteTo(buffer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Writes the event in SSE wire format.</summary>
    public void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (EventName is not null)
        {
            writer.Write("event: "u8);
            Encoding.UTF8.GetBytes(EventName, writer);
            writer.Write("\n"u8);
        }

        var data = Utf8.Span;
        for (var newline = data.IndexOf((byte)'\n'); newline >= 0; newline = data.IndexOf((byte)'\n'))
        {
            WriteLine(writer, data[..newline], "\n"u8);
            data = data[(newline + 1)..];
        }

        WriteLine(writer, data, "\n\n"u8);
    }

    private static void WriteLine(IBufferWriter<byte> writer, ReadOnlySpan<byte> data, ReadOnlySpan<byte> end)
    {
        writer.Write("data: "u8);
        writer.Write(data);
        writer.Write(end);
    }
}

public static class SseReader
{
    /// <summary>
    /// The events of <paramref name="stream"/>, which is closed at the end. Each is valid until the next one is read. Comments and
    /// fields other than <c>event</c> and <c>data</c> are left out. <paramref name="idle"/> is told while the provider is waited for.
    /// An event larger than <paramref name="maxEventBytes"/>, name and data, is an <see cref="EventTooLargeException"/>. The last event of
    /// a response can hold all of the answer, generated pictures included, so the limit is the one for a complete answer.
    /// </summary>
    public static async IAsyncEnumerable<SseEvent> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken, StreamIdleWatch? idle = null,
        int maxEventBytes = ProviderCall.DefaultMaxAnswerBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await using var owned = stream;
        var parser = new Parser(maxEventBytes);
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

            if (parser.TryReadLast(out var last))
            {
                yield return last;
            }
        }
        finally
        {
            parser.Return();
        }
    }

    /// <summary>Finds the events in a pooled buffer, which grows to the largest event and is moved only when more is read.</summary>
    private sealed class Parser(int maxEventBytes)
    {
        private byte[] _buffer = ArrayPool<byte>.Shared.Rent(4096);

        /// <summary>The end of the bytes received, the start of the line being read, and how far it has been searched for its end.</summary>
        private int _end, _line, _searched;

        /// <summary>The last line ended with \r: a \n that follows, perhaps in the next read, belongs to it.</summary>
        private bool _skipLineFeed;
        private bool _started;

        // The event so far. Nearly every event has one data line, which stays in the buffer.
        private string? _name;
        private int _data, _dataLength = -1;
        private ArrayBufferWriter<byte>? _lines;
        private bool _severalLines;

        /// <summary>A stream repeats a few event names; the last one is reused instead of decoded again.</summary>
        private string? _lastName;

        public bool TryRead(out SseEvent evt)
        {
            while (true)
            {
                if (_skipLineFeed && _line < _end)
                {
                    _skipLineFeed = false;
                    if (_buffer[_line] == '\n')
                    {
                        _line++;
                        _searched = _line;
                    }
                }

                var at = _buffer.AsSpan(_searched, _end - _searched).IndexOfAny((byte)'\r', (byte)'\n');
                if (at < 0)
                {
                    _searched = _end;
                    evt = default;
                    return false;
                }

                var start = _line;
                var end = _searched + at;
                _skipLineFeed = _buffer[end] == '\r';
                _line = _searched = end + 1;
                if (!ReadLine(start, end) && TryTake(out evt))
                {
                    return true;
                }
            }
        }

        /// <summary>At the end of the stream: an event whose last line or closing empty line is missing.</summary>
        public bool TryReadLast(out SseEvent evt)
        {
            if (_line < _end)
            {
                ReadLine(_line, _end);
                _line = _searched = _end;
            }

            return TryTake(out evt);
        }

        /// <summary>Room for more bytes. Invalidates the events read so far.</summary>
        public Memory<byte> Free()
        {
            var keep = _dataLength >= 0 && !_severalLines ? _data : _line;
            if (keep > 0)
            {
                _buffer.AsSpan(keep, _end - keep).CopyTo(_buffer);
                _data -= keep;
                _line -= keep;
                _searched -= keep;
                _end -= keep;
            }

            if (_end == _buffer.Length)
            {
                if (_end >= maxEventBytes)
                {
                    throw TooLarge();
                }

                var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(_buffer.Length * 2L, maxEventBytes));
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
        }

        /// <summary>Takes in one line; false for the empty line that ends an event.</summary>
        private bool ReadLine(int start, int end)
        {
            if (!_started)
            {
                _started = true;
                if (_buffer.AsSpan(start, end - start).StartsWith("\uFEFF"u8))
                {
                    start += 3; // a byte order mark
                }
            }

            var line = _buffer.AsSpan(start, end - start);
            if (line.IsEmpty)
            {
                return false;
            }

            var colon = line.IndexOf((byte)':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? line.Length : colon + 1;
            if (value < line.Length && line[value] == ' ')
            {
                value++;
            }

            if (field.SequenceEqual("data"u8))
            {
                AddData(start + value, line[value..]);
            }
            else if (field.SequenceEqual("event"u8))
            {
                _name = _lastName is not null && Ascii.Equals(line[value..], _lastName) ? _lastName : _lastName = Encoding.UTF8.GetString(line[value..]);
            }

            return true;
        }

        private void AddData(int start, ReadOnlySpan<byte> value)
        {
            if (_dataLength < 0)
            {
                _data = start;
                _dataLength = value.Length;
                return;
            }

            _lines ??= new ArrayBufferWriter<byte>();
            if (!_severalLines)
            {
                _severalLines = true;
                _lines.ResetWrittenCount();
                _lines.Write(_buffer.AsSpan(_data, _dataLength));
            }

            if (_lines.WrittenCount + value.Length >= maxEventBytes)
            {
                throw TooLarge();
            }

            _lines.Write("\n"u8);
            _lines.Write(value);
        }

        private EventTooLargeException TooLarge() => new($"An event of the stream is larger than {maxEventBytes / (1024 * 1024)} MB.");

        /// <summary>The event read so far, if it has data, and starts the next.</summary>
        private bool TryTake(out SseEvent evt)
        {
            var found = _dataLength >= 0;
            evt = default;
            if (found)
            {
                var data = _severalLines ? _lines!.WrittenMemory : _buffer.AsMemory(_data, _dataLength);
                // A server that cuts a character in two: clients and the JSON reader need valid UTF-8, so it is replaced.
                evt = Utf8.IsValid(data.Span) ? new SseEvent(_name, data) : new SseEvent(_name, Encoding.UTF8.GetString(data.Span));
            }

            _name = null;
            _dataLength = -1;
            _severalLines = false;
            return found;
        }
    }
}

/// <summary>An event of a stream that is larger than is read (<see cref="ProviderCall.MaxAnswerBytes"/>).</summary>
public sealed class EventTooLargeException(string message) : IOException(message);

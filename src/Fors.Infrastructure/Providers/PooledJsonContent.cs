using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// A JSON request body, serialised once into a pooled buffer: a large prompt as an array of its own would go to the large object heap
/// on every attempt. The buffer goes back to the pool when the content is disposed <em>and</em> no write of it is under way:
/// <see cref="HttpClient"/> may finish a request (an early answer, a cancellation) while its body is still being written, and a
/// buffer returned then could be sent with another request's text in it.
/// </summary>
internal sealed class PooledJsonContent : HttpContent
{
    /// <summary>Text goes upstream as UTF-8. The default encoder writes å as <c>\u00e5</c>, three times the size; it is meant for JSON inside HTML.</summary>
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true };

    private readonly PooledBuffer _buffer = new();

    /// <summary>The owner and every write under way; the buffer is returned when it reaches 0.</summary>
    private int _users = 1;
    private int _disposed;

    public PooledJsonContent(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        using (var writer = new Utf8JsonWriter(_buffer, WriterOptions))
        {
            body.WriteTo(writer);
        }

        Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    /// <summary>
    /// The body without the fields that <paramref name="leaveOut"/> names, and with those of <paramref name="add"/>. The body itself is not
    /// changed: the next target of the alias may need it as it is.
    /// </summary>
    public PooledJsonContent(JsonObject body, IReadOnlySet<string> leaveOut, JsonObject add)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(leaveOut);
        ArgumentNullException.ThrowIfNull(add);
        using (var writer = new Utf8JsonWriter(_buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in add)
            {
                Write(writer, name, value);
            }

            foreach (var (name, value) in body)
            {
                if (!leaveOut.Contains(name) && !add.ContainsKey(name))
                {
                    Write(writer, name, value);
                }
            }

            writer.WriteEndObject();
        }

        Headers.ContentType = new MediaTypeHeaderValue("application/json");

        static void Write(Utf8JsonWriter writer, string name, JsonNode? value)
        {
            writer.WritePropertyName(name);
            if (value is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                value.WriteTo(writer);
            }
        }
    }

    /// <summary>The body as it is sent, for signing it. Valid until the content is disposed.</summary>
    public ReadOnlyMemory<byte> Written => _buffer.Written;

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ObjectDisposedException.ThrowIf(!TryUse(), this);
        try
        {
            await stream.WriteAsync(_buffer.Written, cancellationToken);
        }
        finally
        {
            Release();
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _buffer.Length;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Release();
        }

        base.Dispose(disposing);
    }

    private bool TryUse()
    {
        var users = Volatile.Read(ref _users);
        while (users > 0)
        {
            var seen = Interlocked.CompareExchange(ref _users, users + 1, users);
            if (seen == users)
            {
                return true;
            }

            users = seen;
        }

        return false;
    }

    private void Release()
    {
        if (Interlocked.Decrement(ref _users) == 0)
        {
            _buffer.Return();
        }
    }

    /// <summary>A growing buffer from the shared pool.</summary>
    private sealed class PooledBuffer : IBufferWriter<byte>
    {
        private byte[] _bytes = ArrayPool<byte>.Shared.Rent(4096);

        public int Length { get; private set; }

        public ReadOnlyMemory<byte> Written => _bytes.AsMemory(0, Length);

        public void Advance(int count) => Length += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _bytes.AsMemory(Length);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _bytes.AsSpan(Length);
        }

        public void Return()
        {
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = [];
        }

        private void Grow(int sizeHint)
        {
            var needed = Math.Max(sizeHint, 1);
            if (_bytes.Length - Length >= needed)
            {
                return;
            }

            var larger = ArrayPool<byte>.Shared.Rent(checked(Math.Max(_bytes.Length * 2, Length + needed)));
            Written.CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = larger;
        }
    }
}

using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.OpenAI;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>
/// Streams are relayed as bytes from a reused buffer. The reader must find the same events however the bytes are split over reads,
/// and the relay must never hold an event back while it waits for the next.
/// </summary>
public sealed class StreamRelayTests(GatewayFixture fixture)
{
    private const string Mixed =
        "\uFEFF: comment\r\nevent: message_start\r\ndata: {\"text\":\"Hej å 😀\"}\r\n\r\n" +
        "event: delta\ndata: one\n\nevent: delta\ndata: two\n\nevent: delta2\ndata:three\n\n" +
        "data: first\rdata:\rdata:  third\r\r" +
        "id: 7\nretry: 10\n\ndata\n\nevent: no data\n\n" +
        "data: after\n\ndata: [DONE]\n\ndata: unfinished";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Events_are_the_same_however_the_bytes_are_split()
    {
        SseEvent[] expected =
        [
            new("message_start", """{"text":"Hej å 😀"}"""), new("delta", "one"), new("delta", "two"), new("delta2", "three"),
            new(null, "first\n\n third"), new(null, ""), new(null, "after"), new(null, SseEvent.Done), new(null, "unfinished"),
        ];
        var bytes = Encoding.UTF8.GetBytes(Mixed);
        for (var size = 1; size <= bytes.Length; size++)
        {
            (await ReadAsync(new ChunkedStream(bytes, size))).SequenceEqual(expected).ShouldBeTrue($"{size} bytes per read");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(4096)]
    [InlineData(1_000_000)]
    public async Task Events_larger_than_the_buffer_are_read_whole(int size)
    {
        // Pictures and long tool calls come as one event of any size, between small ones.
        var data = new[] { "a", new string('å', 5000), "b", new string('x', 4096), new string('y', 200_000), "c" };
        var bytes = Encoding.UTF8.GetBytes(string.Concat(data.Select(d => $"data: {d}\n\n")));
        (await ReadAsync(new ChunkedStream(size == 1 ? bytes[..30_000] : bytes, size))).Select(e => e.Data).Take(3).ShouldBe(data[..3]);
        if (size > 1)
        {
            (await ReadAsync(new ChunkedStream(bytes, size))).Select(e => e.Data).ShouldBe(data);
        }
    }

    /// <summary>Some servers cut a character in two: as raw bytes, or as half of an escaped emoji. The stream must survive both.</summary>
    [Fact]
    public async Task A_character_cut_in_two_does_not_break_the_stream()
    {
        byte[] cut = [.. """data: {"choices":[{"index":0,"delta":{"content":"a\n"""u8, 0xF0, 0x9F, .. "\"}}]}\n\n"u8];
        var evt = (await ReadAsync(new MemoryStream(cut))).ShouldHaveSingleItem();
        evt.Data.ShouldContain("\uFFFD"); // replaced, so that clients get valid UTF-8
        System.Text.Unicode.Utf8.IsValid(evt.Utf8.Span).ShouldBeTrue();

        var half = """{"choices":[{"index":0,"delta":{"content":"a\ud83d"}}]}""";
        foreach (var chunk in new[] { evt, new SseEvent(null, half) })
        {
            OpenAICompatibleAdapter.TransformChunk(chunk, new UsageAccumulator(), clientWantsUsage: false).ShouldBeNull();
        }
    }

    [Fact]
    public async Task An_event_that_ends_with_a_carriage_return_is_given_without_waiting_for_more()
    {
        var pipe = new Pipe();
        await using var events = SseReader.ReadAsync(pipe.Reader.AsStream(), Ct).GetAsyncEnumerator(Ct);
        await pipe.Writer.WriteAsync("data: one\r\n\r"u8.ToArray(), Ct);
        (await events.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue();
        events.Current.Data.ShouldBe("one");
        await pipe.Writer.WriteAsync("\ndata: two\r\n\r\n"u8.ToArray(), Ct);
        (await events.MoveNextAsync()).ShouldBeTrue();
        events.Current.Data.ShouldBe("two");
        await pipe.Writer.CompleteAsync();
        (await events.MoveNextAsync()).ShouldBeFalse();
    }

    /// <summary>The provider sends some events at once, then waits until the client has them all: a token held back would hang here.</summary>
    [Fact]
    public async Task Every_event_reaches_the_client_before_the_provider_sends_the_next_and_a_burst_is_one_write()
    {
        var provider = new Pipe();
        await using var gateway = Gateway(provider.Reader.AsStream(), out var client);
        using (client)
        {
            using var response = await SendAsync(client, StartAsync(provider, Chunk("a")));
            var body = await response.Content.ReadAsStreamAsync(Ct);
            await ExpectAsync(body, Chunk("a"));
            foreach (var burst in new[] { Chunk("b"), string.Concat(Enumerable.Range(0, 40).Select(i => Chunk($"åäö {i}"))), Chunk("c") + "data: [DONE]\n\n" })
            {
                await provider.Writer.WriteAsync(Encoding.UTF8.GetBytes(burst), Ct);
                await ExpectAsync(body, burst);
            }

            await provider.Writer.CompleteAsync();
            (await body.ReadAsync(new byte[1], Ct)).ShouldBe(0);
        }

        // One write for each time the provider sent something, not one for each of the 44 events.
        gateway.Services.GetRequiredService<FlushCounter>().Flushes.ShouldBeInRange(4, 8);
    }

    [Fact]
    public async Task What_arrived_before_the_provider_broke_off_reaches_the_client()
    {
        await using var gateway = Gateway(new BreakingStream(Encoding.UTF8.GetBytes(Chunk("a") + Chunk("b"))), out var client);
        var key = await fixture.CreateKeyAsync();
        using (client)
        {
            using var response = await SendAsync(client, Task.CompletedTask, key);
            (await response.Content.ReadAsStringAsync(Ct)).ShouldBe(Chunk("a") + Chunk("b"));
            var usage = await fixture.UsageForKeyAsync(key.Id);
            usage.Outcome.ShouldBe(RequestOutcome.ProviderError);
            usage.ErrorCode.ShouldBe("stream_interrupted");
            usage.TimeToFirstTokenMs.ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task A_client_that_leaves_in_the_middle_ends_the_request()
    {
        var provider = new Pipe();
        await using var gateway = Gateway(provider.Reader.AsStream(), out var client);
        var key = await fixture.CreateKeyAsync();
        using (client)
        {
            using var left = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var response = await SendAsync(client, StartAsync(provider, Chunk("a")), key, left.Token);
            var body = await response.Content.ReadAsStreamAsync(Ct);
            await ExpectAsync(body, Chunk("a"));
            await left.CancelAsync();
            response.Dispose();
            (await fixture.UsageForKeyAsync(key.Id)).Outcome.ShouldBe(RequestOutcome.ClientCancelled);
        }
    }

    private static string Chunk(string text) =>
        "data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = new JsonObject { ["content"] = text } }), ["usage"] = null }
            .ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n\n";

    private static async Task StartAsync(Pipe provider, string first) => await provider.Writer.WriteAsync(Encoding.UTF8.GetBytes(first), Ct);

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, Task provider, TestKey? key = null, CancellationToken? cancel = null)
    {
        await provider;
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"eu/ok","stream":true,"messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", (key ?? await fixture.CreateKeyAsync()).Secret);
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel ?? Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return response;
    }

    private static async Task ExpectAsync(Stream body, string expected)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(expected)];
        await body.ReadExactlyAsync(bytes, Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Encoding.UTF8.GetString(bytes).ShouldBe(expected);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Gateway(Stream provider, out HttpClient client)
    {
        var gateway = fixture.Derive(services =>
        {
            services.AddSingleton<FlushCounter>();
            services.AddSingleton<IStartupFilter>(p => p.GetRequiredService<FlushCounter>());
            services.AddSingleton(new ProviderHttpClient(new StreamHandler(provider)));
        });
        client = gateway.CreateHttpsClient(allowAutoRedirect: true);
        return gateway;
    }

    private static async Task<List<SseEvent>> ReadAsync(Stream stream)
    {
        var events = new List<SseEvent>();
        await foreach (var evt in SseReader.ReadAsync(stream, Ct))
        {
            events.Add(evt.Detached());
        }

        return events;
    }

    private sealed class StreamHandler(Stream stream) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream) { Headers = { ContentType = new("text/event-stream") } },
            });
    }

    /// <summary>Gives at most <paramref name="size"/> bytes per read.</summary>
    private sealed class ChunkedStream(byte[] bytes, int size) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(size, buffer.Length)], cancellationToken);
    }

    /// <summary>Gives all its bytes at once and then fails, like a connection that is reset.</summary>
    private sealed class BreakingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == Length ? ValueTask.FromException<int>(new IOException("reset")) : base.ReadAsync(buffer, cancellationToken);
    }

    /// <summary>Counts the flushes of response bodies.</summary>
    private sealed class FlushCounter : IStartupFilter
    {
        private int _flushes;
        public int Flushes => _flushes;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (http, step) =>
            {
                var inner = http.Features.GetRequiredFeature<IHttpResponseBodyFeature>();
                http.Features.Set<IHttpResponseBodyFeature>(new Counting(inner, this));
                await step(http);
            });
            next(app);
        };

        private sealed class Counting(IHttpResponseBodyFeature inner, FlushCounter counter) : IHttpResponseBodyFeature
        {
            private readonly CountingWriter _writer = new(inner.Writer, counter);
            public Stream Stream => inner.Stream;
            public PipeWriter Writer => _writer;
            public Task CompleteAsync() => inner.CompleteAsync();
            public void DisableBuffering() => inner.DisableBuffering();
            public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default) => inner.SendFileAsync(path, offset, count, cancellationToken);
            public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);
        }

        private sealed class CountingWriter(PipeWriter inner, FlushCounter counter) : PipeWriter
        {
            public override void Advance(int bytes) => inner.Advance(bytes);
            public override void CancelPendingFlush() => inner.CancelPendingFlush();
            public override void Complete(Exception? exception = null) => inner.Complete(exception);
            public override Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);
            public override Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);
            public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref counter._flushes);
                return inner.FlushAsync(cancellationToken);
            }
        }
    }
}

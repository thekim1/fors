using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Gateway.Requests;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>What a client can make the gateway read and hold: nothing past the key's limits, and never more than there is room for.</summary>
public sealed class BodyMemoryTests(GatewayFixture fixture)
{
    private const int Kilobyte = 1024;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GatewayOptions Options(long maxBuffered) => new()
    {
        MaxRequestBodyBytes = 1000 * Kilobyte, MaxAudioRequestBodyBytes = 1000 * Kilobyte, MaxImageRequestBodyBytes = 1000 * Kilobyte, MaxDocumentRequestBodyBytes = 1000 * Kilobyte,
        MaxBufferedBodyBytes = maxBuffered,
    };

    [Fact]
    public async Task A_key_over_its_rate_limit_is_refused_before_its_body_is_read()
    {
        var key = await fixture.CreateKeyAsync(k => k.RequestsPerMinute = 1);
        await TestClock.InOneRateLimitMinuteAsync();
        (await fixture.SendAsync(key)).Dispose();
        (await fixture.SendAsync(key)).Dispose(); // refused by the store, which the gateway remembers

        // Read first, this would be 400 invalid_request.
        using var response = await fixture.SendRawAsync(key, "/v1/chat/completions", "{ not json");

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeInRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(120));
        response.Headers.GetValues("x-ratelimit-remaining-requests").Single().ShouldBe("0");
        (await fixture.UsageAsync(response)).Outcome.ShouldBe(RequestOutcome.RateLimited); // recorded like any other
    }

    [Fact]
    public async Task A_key_with_all_its_requests_in_progress_is_refused_before_its_body_is_read()
    {
        var key = await fixture.CreateKeyAsync(k => k.MaxConcurrentRequests = 1);
        // The first request holds the slot from the start: its body has not arrived.
        using var body = new WaitingContent();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = body };
        request.Headers.Authorization = new("Bearer", key.Secret);
        var first = fixture.Client.SendAsync(request, Ct);
        await body.Started.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var admission = fixture.Services.GetRequiredService<RequestAdmission>();
        for (var attempt = 0; admission.InProgressOf(key.Id) == 0; attempt++)
        {
            attempt.ShouldBeLessThan(600);
            await Task.Delay(50, Ct);
        }

        using (var second = await fixture.SendRawAsync(key, "/v1/chat/completions", "{ not json"))
        {
            second.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        }

        body.Finish();
        (await first).Dispose();

        // The slot is free again.
        using var third = await fixture.SendRawAsync(key, "/v1/chat/completions", "{ not json");
        third.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void One_key_can_take_half_and_all_keys_together_no_more_than_the_limit()
    {
        var memory = new BodyMemory(new StaticOptions(Options(4096 * Kilobyte)));
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        using var a1 = memory.For(a);
        using var a2 = memory.For(a);
        using var a3 = memory.For(a);
        a1.TryGrow(900 * Kilobyte).ShouldBeTrue();
        a2.TryGrow(500 * Kilobyte).ShouldBeTrue();
        a3.TryGrow(600 * Kilobyte).ShouldBeFalse(); // over half, with buffers as large as the pool gives them
        a3.TryGrow(BodyMemory.Uncounted).ShouldBeTrue(); // small bodies are not counted
        memory.Used.ShouldBe(1536 * Kilobyte);

        using var b1 = memory.For(b);
        b1.TryGrow(1000 * Kilobyte).ShouldBeTrue();
        b1.TryGrow(2000 * Kilobyte).ShouldBeTrue(); // only what it grows by is added
        using var c1 = memory.For(c);
        c1.TryGrow(600 * Kilobyte).ShouldBeFalse(); // over the limit for all
        memory.Used.ShouldBe(3584 * Kilobyte);

        a1.Dispose();
        a1.Dispose();
        memory.Used.ShouldBe(2560 * Kilobyte);
        c1.TryGrow(600 * Kilobyte).ShouldBeTrue();
        a3.TryGrow(300 * Kilobyte).ShouldBeTrue();
        foreach (var hold in new[] { a2, a3, b1, c1 }) { hold.Dispose(); }
        memory.Used.ShouldBe(0);
    }

    [Fact]
    public void The_largest_body_always_fits()
    {
        var (all, perKey) = BodyMemory.Limits(Options(1));
        all.ShouldBe(1024 * Kilobyte);
        perKey.ShouldBe(all);
        BodyMemory.Limits(new GatewayOptions()).All.ShouldBeGreaterThan(new GatewayOptions().MaxDocumentRequestBodyBytes); // from the machine's memory
    }

    [Fact]
    public async Task A_body_takes_memory_as_it_arrives_and_gives_it_back()
    {
        var options = new StaticOptions(Options(1000 * Kilobyte));
        var memory = new BodyMemory(options);
        var reader = new RequestBodyReader(options, memory);

        // An announced length alone takes none: this client says 900 KB and sends 10.
        var (request, error) = await reader.ReadAsync(Json(Prompt(10 * Kilobyte), announced: 900 * Kilobyte), RequestFormat.Json, Guid.NewGuid(), Ct);
        error.ShouldBeNull();
        memory.Used.ShouldBe(0);
        request!.Dispose();

        (request, error) = await reader.ReadAsync(Json(Prompt(700 * Kilobyte)), RequestFormat.Json, Guid.NewGuid(), Ct);
        error.ShouldBeNull();
        memory.Used.ShouldBe(1024 * Kilobyte); // the buffer it is in, not its length

        // No room for another large one, but for a small one.
        var (refused, busy) = await reader.ReadAsync(Json(Prompt(700 * Kilobyte)), RequestFormat.Json, Guid.NewGuid(), Ct);
        refused.ShouldBeNull();
        busy.ShouldBe(GatewayError.TooManyLargeRequests);
        busy!.StatusCode.ShouldBe(503);
        var (small, _) = await reader.ReadAsync(Json(Prompt(Kilobyte)), RequestFormat.Json, Guid.NewGuid(), Ct);
        small.ShouldNotBeNull().Dispose();

        request!.ReleaseJson(); // when a stream starts
        memory.Used.ShouldBe(0);
        request.Dispose();
        memory.Used.ShouldBe(0);

        // Whatever is wrong with a body, its memory comes back.
        (_, error) = await reader.ReadAsync(Json(Prompt(700 * Kilobyte)[..^1]), RequestFormat.Json, Guid.NewGuid(), Ct);
        error.ShouldBe(GatewayError.InvalidJson);
        memory.Used.ShouldBe(0);
    }

    [Fact]
    public async Task An_upload_counts_too_and_a_request_that_ends_without_a_stream_gives_its_memory_back()
    {
        var options = new StaticOptions(Options(1000 * Kilobyte));
        var memory = new BodyMemory(options);
        var reader = new RequestBodyReader(options, memory);

        var (json, _) = await reader.ReadAsync(Json(Prompt(700 * Kilobyte)), RequestFormat.Json, Guid.NewGuid(), Ct);
        (await reader.ReadAsync(await UploadAsync(700 * Kilobyte), RequestFormat.AudioUpload, Guid.NewGuid(), Ct)).Error.ShouldBe(GatewayError.TooManyLargeRequests);
        json.ShouldNotBeNull().Dispose();
        memory.Used.ShouldBe(0);

        var (upload, error) = await reader.ReadAsync(await UploadAsync(700 * Kilobyte), RequestFormat.AudioUpload, Guid.NewGuid(), Ct);
        error.ShouldBeNull();
        memory.Used.ShouldBe(1024 * Kilobyte);
        upload.ShouldNotBeNull().Dispose();
        memory.Used.ShouldBe(0);
    }

    [Fact]
    public async Task A_large_request_there_is_no_room_for_is_told_when_to_try_again()
    {
        var key = await fixture.CreateKeyAsync();
        await using var gateway = fixture.Derive(services => services.Configure<GatewayOptions>(o => o.MaxRequestBodyBytes = 1000 * Kilobyte));
        using var client = gateway.CreateHttpsClient();
        var memory = gateway.Services.GetRequiredService<BodyMemory>();
        var (all, _) = BodyMemory.Limits(gateway.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<GatewayOptions>>().CurrentValue);

        // Others' requests take all of it.
        List<BodyMemory.Hold> held = [];
        for (var size = BodyMemory.PooledSize(all); size > BodyMemory.Uncounted; size /= 2)
        {
            while (memory.For(Guid.NewGuid()) is var hold && hold.TryGrow(size)) { held.Add(hold); }
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions") { Content = new StringContent(Prompt(200 * Kilobyte), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new("Bearer", key.Secret);
        using (var refused = await client.SendAsync(request, Ct))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            refused.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(5));
            (await refused.Content.ReadAsStringAsync(Ct)).ShouldContain("service_unavailable");
        }

        held.ForEach(h => h.Dispose());
        memory.Used.ShouldBe(0);
    }

    private static async Task<DefaultHttpContext> UploadAsync(int length)
    {
        using var form = new MultipartFormDataContent { { new StringContent("m"), "model" }, { new ByteArrayContent(new byte[length]), "file", "a.wav" } };
        var http = new DefaultHttpContext();
        http.Request.ContentType = form.Headers.ContentType!.ToString();
        http.Request.ContentLength = form.Headers.ContentLength;
        http.Request.Body = new MemoryStream(await form.ReadAsByteArrayAsync(Ct));
        return http;
    }

    [Theory]
    [InlineData(65_536, 100_000L, 1_000_000L, 100_001)] // no larger than announced
    [InlineData(65_536, 900_000L, 1_000_000L, 131_072)]
    [InlineData(65_536, null, 1_000_000L, 131_072)]
    [InlineData(65_536, 900_000L, 65_536L, 65_537)] // one more than allowed, to see that there is more
    [InlineData(65_536, 10L, 1_000_000L, 131_072)] // more than announced
    public void A_full_buffer_doubles_up_to_what_the_body_can_be(int length, long? announced, long max, long expected) =>
        BodyMemory.NextSize(length, announced, max).ShouldBe(expected);

    private static string Prompt(int length) => $$"""{"model":"m","input":"{{new string('a', length)}}"}""";

    private static DefaultHttpContext Json(string body, long? announced = null)
    {
        var http = new DefaultHttpContext();
        var bytes = Encoding.UTF8.GetBytes(body);
        http.Request.ContentType = "application/json";
        http.Request.ContentLength = announced ?? bytes.Length;
        http.Request.Body = new MemoryStream(bytes);
        return http;
    }

    /// <summary>A body that begins and then waits for <see cref="Finish"/>.</summary>
    private sealed class WaitingContent : HttpContent
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WaitingContent() => Headers.ContentType = new("application/json");

        public Task Started => _started.Task;

        public void Finish() => _finish.TrySetResult();

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync("{"u8.ToArray());
            await stream.FlushAsync();
            _started.TrySetResult();
            await _finish.Task;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}

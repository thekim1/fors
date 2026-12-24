using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Requests;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.OpenAI;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>A provider that breaks, floods or goes silent after its headers is a failed provider like one that refuses the connection.</summary>
public sealed class BreakingProviderTests(GatewayFixture fixture)
{
    private const string Event = """data: {"choices":[{"index":0,"delta":{"content":"Hej"}}]}""" + "\n\n";
    private const string Answer = """{"choices":[{"index":0,"message":{"role":"assistant","content":"ok"}}],"usage":{"prompt_tokens":1,"completion_tokens":1}}""";

    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(800);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<ProviderType, GatewayEndpoint, string> CompleteAnswers => new()
    {
        { ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, """{"messages":[{"role":"user","content":"x"}]}""" },
        { ProviderType.OpenAICompatible, GatewayEndpoint.Embeddings, """{"input":"x"}""" },
        { ProviderType.OpenAICompatible, GatewayEndpoint.ImageGenerations, """{"prompt":"x"}""" },
        // Reasoning with tools goes through the Responses API.
        { ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, """{"messages":[{"role":"user","content":"x"}],"reasoning_effort":"high","tools":[{"type":"function","function":{"name":"f"}}]}""" },
        { ProviderType.Anthropic, GatewayEndpoint.ChatCompletions, """{"messages":[{"role":"user","content":"x"}]}""" },
        { ProviderType.Anthropic, GatewayEndpoint.AnthropicMessages, """{"messages":[{"role":"user","content":"x"}],"max_tokens":5}""" },
        { ProviderType.Anthropic, GatewayEndpoint.AnthropicCountTokens, """{"messages":[{"role":"user","content":"x"}]}""" },
    };

    [Theory]
    [MemberData(nameof(CompleteAnswers))]
    public async Task A_connection_that_breaks_in_an_answer_is_a_connection_failure(ProviderType type, GatewayEndpoint endpoint, string body)
    {
        var failure = await FailureAsync(type, endpoint, body, HttpStatusCode.OK, new Script(Text(Answer[..40]), Fail(new IOException("reset"))));
        (failure.StatusCode, failure.Cause, failure.Reason).ShouldBe((502, ProviderFailureCause.ConnectionFailed, "connection_error:answer"));
        (failure.CanFallBack, failure.CountsAgainstCircuit, failure.IsRetryable).ShouldBe((true, true, true));
    }

    [Fact]
    public async Task An_answer_that_cannot_be_decompressed_is_an_invalid_answer()
    {
        var failure = await FailureAsync(ProviderType.OpenAICompatible, GatewayEndpoint.Embeddings, "{}", HttpStatusCode.OK, new Script(Fail(new InvalidDataException("bad gzip"))));
        (failure.StatusCode, failure.Cause, failure.Reason, failure.CanFallBack).ShouldBe((502, ProviderFailureCause.InvalidAnswer, "invalid_encoding", true));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "http_503", true)]
    [InlineData(HttpStatusCode.BadRequest, "http_400", false)]
    public async Task An_error_whose_body_breaks_keeps_its_status(HttpStatusCode status, string reason, bool fallsBack)
    {
        var failure = await FailureAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, "{}", status, new Script(Text("""{"error":{"""), Fail(new IOException("reset"))));
        (failure.StatusCode, failure.Reason, failure.Body, failure.CanFallBack).ShouldBe(((int)status, reason, null, fallsBack));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_over_the_limit_is_refused_without_being_kept(bool declared)
    {
        const int Max = 100_000;
        var stream = new Script([.. Enumerable.Repeat(Text(new string(' ', 10_000)), 50)]);
        var failure = await FailureAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, "{}", HttpStatusCode.OK, stream, declared ? 500_000 : null,
            call => call with { MaxAnswerBytes = Max });
        (failure.StatusCode, failure.Cause, failure.Reason, failure.IsRetryable).ShouldBe((502, ProviderFailureCause.InvalidAnswer, "answer_too_large", false));
        stream.Sent.ShouldBeLessThanOrEqualTo(declared ? 0 : Max + 10_000);
        stream.Closed.ShouldBeTrue();
    }

    [Fact]
    public async Task An_answer_of_exactly_the_limit_is_read()
    {
        var answer = Answer.PadRight(40_000);
        var result = await SendAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, "{}", HttpStatusCode.OK,
            new Script(Text(answer[..16_384]), Text(answer[16_384..])), null, call => call with { MaxAnswerBytes = answer.Length });
        using var json = result.ShouldBeOfType<ProviderJsonResult>();
        Encoding.UTF8.GetString(json.Body.Span).ShouldBe(answer);
    }

    [Theory]
    [InlineData(ProviderType.OpenAICompatible)]
    [InlineData(ProviderType.Anthropic)]
    public async Task A_stream_that_goes_silent_ends(ProviderType type)
    {
        var stream = new Script(Text(type == ProviderType.Anthropic
            ? "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"m\",\"model\":\"m\",\"usage\":{\"input_tokens\":1}}}\n\n" : Event), Silence);
        using var result = (await SendAsync(type, GatewayEndpoint.ChatCompletions, Streamed, HttpStatusCode.OK, stream)).ShouldBeOfType<ProviderStreamResult>();
        await Should.ThrowAsync<StreamIdleException>(() => CountAsync(result));
        stream.Closed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_stream_that_is_silent_from_the_start_is_a_timeout()
    {
        var stream = new Script(Silence);
        (await SendAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, Streamed, HttpStatusCode.OK, stream)).ShouldBeSameAs(ProviderFailure.Timeout);
        stream.Closed.ShouldBeTrue();
    }

    [Fact]
    public async Task Keep_alive_comments_and_a_client_that_reads_slowly_do_not_end_a_stream()
    {
        Step[] alive = [.. Enumerable.Range(0, 8).SelectMany(_ => new[] { Pause(Limit / 4), Text(": still thinking\n\n") })]; // twice the limit
        using var result = (await SendAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, Streamed, HttpStatusCode.OK,
            new Script([Text(Event), .. alive, Text(Event), Text(Event)]))).ShouldBeOfType<ProviderStreamResult>();
        var events = 0;
        await foreach (var _ in result.Events.WithCancellation(Ct))
        {
            if (++events == 2)
            {
                await Task.Delay(Limit * 2, Ct); // the client is slow, the provider is not asked for more meanwhile
            }
        }

        events.ShouldBe(3);
    }

    [Fact]
    public async Task Without_an_idle_limit_a_stream_may_be_silent()
    {
        using var result = (await SendAsync(ProviderType.OpenAICompatible, GatewayEndpoint.ChatCompletions, Streamed, HttpStatusCode.OK,
            new Script(Text(Event), Pause(Limit * 2), Text(Event)), null, call => call with { StreamIdleTimeout = TimeSpan.Zero })).ShouldBeOfType<ProviderStreamResult>();
        (await CountAsync(result)).ShouldBe(2);
    }

    [Fact]
    public async Task A_broken_answer_falls_back_and_counts_as_the_providers_failure()
    {
        await using var gateway = Gateway(new Script(Text(Answer[..40]), Fail(new IOException("reset"))));
        var key = await fixture.CreateKeyAsync();
        using var client = gateway.CreateHttpsClient();
        using var response = await client.SendAsync(Request(key, await fixture.CreateRouteAsync("eu/ok", "onprem/ok")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (response.Headers.GetValues("x-fors-provider").Single(), response.Headers.GetValues("x-fors-fallbacks").Single()).ShouldBe(("onprem", "1"));
        await gateway.Services.GetRequiredService<FailedAttemptRecorder>().FlushAsync(Ct);
        await using var scope = gateway.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().FailedAttempts.AsNoTracking()
            .OrderByDescending(f => f.Id).FirstAsync(f => f.ModelDeploymentId == fixture.DeploymentId("eu/ok"), Ct);
        (row.Cause, row.StatusCode, row.FollowedCount).ShouldBe((ProviderFailureCause.ConnectionFailed, 502, 1));
    }

    [Fact]
    public async Task A_broken_answer_without_a_fallback_is_a_provider_error_not_an_internal_one()
    {
        await using var gateway = Gateway(new Script(Text(Answer[..40]), Fail(new IOException("reset"))));
        using var client = gateway.CreateHttpsClient();
        using var response = await client.SendAsync(Request(await fixture.CreateKeyAsync(), "eu/ok"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["error"]!["code"]!.GetValue<string>().ShouldBe(GatewayErrorCodes.AllProvidersFailed);
        response.Headers.GetValues("x-fors-fallbacks").Single().ShouldBe("1"); // the last candidate is tried once more
    }

    [Fact]
    public async Task A_stream_that_goes_silent_ends_the_answer_and_is_recorded_as_interrupted()
    {
        await using var gateway = Gateway(new Script(Text(Event), Silence));
        var key = await fixture.CreateKeyAsync();
        using var client = gateway.CreateHttpsClient();
        using var response = await client.SendAsync(Request(key, "eu/ok", stream: true), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("Hej");

        await gateway.Services.GetRequiredService<UsageWriter>().FlushAsync(Ct);
        var usage = await fixture.UsageForKeyAsync(key.Id);
        (usage.Outcome, usage.StatusCode, usage.ErrorCode).ShouldBe((RequestOutcome.ProviderError, 502, "stream_interrupted"));
        usage.OutputTokens.ShouldBeGreaterThan(0); // what was sent is still charged
    }

    /// <summary>A gateway whose provider <c>eu</c> answers with <paramref name="script"/>, and every other with a complete answer.</summary>
    private WebApplicationFactory<Program> Gateway(Script script) => fixture.Derive(services =>
    {
        services.RemoveAll<ProviderHttpClient>();
        services.AddSingleton(new ProviderHttpClient(new Handler(async request =>
            (await request.Content!.ReadAsStringAsync(Ct)).Contains("\"eu-ok\"", StringComparison.Ordinal)
                ? Response(HttpStatusCode.OK, script.Again()) : Response(HttpStatusCode.OK, new Script(Text(Answer))))));
        services.PostConfigure<GatewayOptions>(o => o.StreamIdleTimeout = Limit);
    });

    private static HttpRequestMessage Request(TestKey key, string model, bool stream = false) => new(HttpMethod.Post, "/v1/chat/completions")
    {
        Content = new StringContent(new JsonObject
        {
            ["model"] = model, ["stream"] = stream, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Hej" }),
        }.ToJsonString(), Encoding.UTF8, "application/json"),
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key.Secret) },
    };

    private const string Streamed = """{"stream":true,"messages":[{"role":"user","content":"x"}]}""";

    private static async Task<ProviderFailure> FailureAsync(ProviderType type, GatewayEndpoint endpoint, string body, HttpStatusCode status, Script script, long? length = null,
        Func<ProviderCall, ProviderCall>? change = null) =>
        (await SendAsync(type, endpoint, body, status, script, length, change)).ShouldBeOfType<ProviderFailure>();

    private static async Task<ProviderResult> SendAsync(ProviderType type, GatewayEndpoint endpoint, string body, HttpStatusCode status, Script script, long? length = null,
        Func<ProviderCall, ProviderCall>? change = null)
    {
        var request = JsonNode.Parse(body)!.AsObject();
        request["model"] = "m";
        var call = new ProviderCall(new ProviderAccount { Name = "p", Type = type, BaseUrl = "http://upstream/v1", TimeoutSeconds = 30 },
            new ModelDeployment { Name = "m", UpstreamModel = "m" }, endpoint, request, request["stream"] is not null, "key", false, StreamIdleTimeout: Limit);
        using var http = new ProviderHttpClient(new Handler(_ => Task.FromResult(Response(status, script, length))));
        IProviderAdapter adapter = type == ProviderType.Anthropic ? new AnthropicAdapter(http, TimeProvider.System) : new OpenAICompatibleAdapter(http);
        return await adapter.SendAsync(change?.Invoke(call) ?? call, Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    private static HttpResponseMessage Response(HttpStatusCode status, Script script, long? length = null)
    {
        var content = new StreamContent(script);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentLength = length;
        return new HttpResponseMessage(status) { Content = content };
    }

    private static async Task<int> CountAsync(ProviderStreamResult stream)
    {
        var count = 0;
        await foreach (var _ in stream.Events.WithCancellation(Ct))
        {
            count++;
        }

        return count;
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
    }

    /// <summary>One read of a <see cref="Script"/>: wait, then fail or give the text (none: go on to the next).</summary>
    private sealed record Step(TimeSpan Wait, string? Text, Exception? Failure);

    private static Step Text(string text) => new(TimeSpan.Zero, text, null);

    private static Step Fail(Exception failure) => new(TimeSpan.Zero, null, failure);

    private static Step Pause(TimeSpan wait) => new(wait, null, null);

    private static Step Silence { get; } = Pause(TimeSpan.FromSeconds(60));

    /// <summary>A body that follows a script, then ends.</summary>
    private sealed class Script(params Step[] steps) : Stream
    {
        private int _next;

        public bool Closed { get; private set; }

        public int Sent { get; private set; }

        public Script Again() => new(steps);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_next < steps.Length)
            {
                var step = steps[_next++];
                if (step.Wait > TimeSpan.Zero)
                {
                    await Task.Delay(step.Wait, cancellationToken);
                }

                if (step.Failure is { } failure)
                {
                    throw failure;
                }

                if (step.Text is { } text)
                {
                    var fits = Math.Min(text.Length, buffer.Length);
                    if (fits < text.Length)
                    {
                        steps = [.. steps[.._next], Text(text[fits..]), .. steps[_next..]];
                    }

                    Sent += fits;
                    return Encoding.ASCII.GetBytes(text.AsSpan(0, fits), buffer.Span);
                }
            }

            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

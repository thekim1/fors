using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.OpenAI;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Tests;

/// <summary>A stream is only opened towards the client when the provider's first event has arrived and is not an error.</summary>
public sealed class StreamStartTests(GatewayFixture fixture)
{
    private const string Chunk = """data: {"choices":[{"index":0,"delta":{"content":"Half an answer"}}]}""" + "\n\n";
    private const string Overloaded = "event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\",\"message\":\"Overloaded\"}}\n\n";
    private const string ServerError = """data: {"error":{"message":"The server had an error","type":"server_error","code":null}}""" + "\n\n";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A provider that opens every stream with 200 and sends <paramref name="sse"/>, first on a route.</summary>
    private async Task<(Guid Provider, string Name, string Route)> StreamingAsync(string sse, bool fallback = true, ProviderType type = ProviderType.OpenAICompatible, TimeSpan delay = default)
    {
        var name = "str-" + Guid.NewGuid().ToString("N")[..12];
        var answer = Response.Create().WithStatusCode(200).WithHeader("Content-Type", "text/event-stream").WithBody(sse);
        fixture.Upstream.Given(Request.Create().WithPath("/v1/*").UsingPost().WithBody(new JsonPartialMatcher(new { model = name })))
            .AtPriority(-5).RespondWith(delay > TimeSpan.Zero ? answer.WithDelay(delay) : answer);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var provider = new ProviderAccount
        {
            Name = name, Type = type, Residency = DataResidency.OnPrem, BaseUrl = fixture.Upstream.Url + "/v1",
            AuthMode = type == ProviderType.Anthropic ? ProviderAuthMode.XApiKeyHeader : ProviderAuthMode.Bearer,
            EncryptedCredential = scope.ServiceProvider.GetRequiredService<CredentialProtector>().Protect("key"),
            Capabilities = ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming, TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow,
        };
        var deployment = new ModelDeployment { Name = name + "/m", UpstreamModel = name, Kind = ModelKind.Chat, ProviderAccount = provider, ProviderAccountId = provider.Id };
        var route = new RouteAlias { Name = "test/" + name, Kind = ModelKind.Chat, Targets = [new RouteTarget { ModelDeploymentId = deployment.Id, Priority = 0 }] };
        if (fallback)
        {
            route.Targets.Add(new RouteTarget { ModelDeploymentId = fixture.DeploymentId("onprem/ok"), Priority = 1 });
        }

        db.AddRange(provider, deployment, route);
        await db.SaveChangesAsync(Ct);
        return (provider.Id, name, route.Name);
    }

    private async Task<FailedAttempt> FailedAttemptAsync(Guid provider)
    {
        await fixture.Services.GetRequiredService<FailedAttemptRecorder>().FlushAsync(Ct);
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().FailedAttempts.AsNoTracking().SingleAsync(f => f.ProviderAccountId == provider, Ct);
    }

    private static string Header(HttpResponseMessage response, string name) => response.Headers.GetValues(name).Single();

    [Theory]
    [InlineData(ServerError, ProviderType.OpenAICompatible, ProviderFailureCause.ServerError, 500)]
    [InlineData(Overloaded, ProviderType.Anthropic, ProviderFailureCause.ServerError, 529)]
    [InlineData("", ProviderType.OpenAICompatible, ProviderFailureCause.InvalidAnswer, 502)]
    [InlineData("""{"id":"x","object":"chat.completion","choices":[]}""", ProviderType.OpenAICompatible, ProviderFailureCause.InvalidAnswer, 502)] // not a stream
    public async Task A_stream_that_fails_at_once_falls_back(string sse, ProviderType type, ProviderFailureCause cause, int status)
    {
        var target = await StreamingAsync(sse, type: type);
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (Header(response, "x-fors-provider"), Header(response, "x-fors-fallbacks")).ShouldBe(("onprem", "1"));
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.ShouldContain("Test answer");
        body.ShouldNotContain("error");
        (await fixture.UsageAsync(response)).Outcome.ShouldBe(RequestOutcome.Success);
        var row = await FailedAttemptAsync(target.Provider);
        (row.Cause, row.StatusCode, row.Count, row.FollowedCount).ShouldBe((cause, status, 1, 1));
    }

    [Fact]
    public async Task An_empty_account_reported_in_the_stream_pauses_the_provider()
    {
        var target = await StreamingAsync("""data: {"error":{"message":"You exceeded your current quota","type":"insufficient_quota","code":"insufficient_quota"}}""" + "\n\n");
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.Services.GetRequiredService<ICircuitBreakerStore>().GetOpenAsync([target.Provider], Ct))[target.Provider].ShouldBe(CircuitReason.OutOfCredit);
    }

    [Theory]
    [InlineData(ProviderType.OpenAICompatible, """data: {"error":{"message":"Prompt too long","type":"invalid_request_error","code":"context_length_exceeded"}}""" + "\n\n")]
    [InlineData(ProviderType.Anthropic, "event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"Prompt too long\"}}\n\n")]
    public async Task The_clients_own_error_is_answered_as_400_without_a_fallback(ProviderType type, string sse)
    {
        var target = await StreamingAsync(sse, type: type);
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["error"]!["message"]!.GetValue<string>().ShouldContain("Prompt too long");
    }

    [Fact]
    public async Task Without_another_provider_the_client_gets_an_http_error()
    {
        var target = await StreamingAsync(ServerError, fallback: false);
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await fixture.UsageAsync(response)).Outcome.ShouldBe(RequestOutcome.ProviderError);
    }

    [Fact]
    public async Task An_error_later_in_the_stream_is_passed_on_and_recorded_as_the_providers()
    {
        var target = await StreamingAsync(Chunk + ServerError + "data: [DONE]\n\n");
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.ShouldContain("Half an answer");
        body.ShouldContain("The server had an error");
        body.ShouldNotContain("Test answer");
        var usage = await fixture.UsageAsync(response);
        (usage.Outcome, usage.StatusCode, usage.ErrorCode, usage.ProviderName).ShouldBe((RequestOutcome.ProviderError, 502, "stream_interrupted", target.Name));
        usage.OutputTokens.ShouldBeGreaterThan(0); // what was sent is still charged
        usage.ProviderFirstTokenMs.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("""{"choices":[{"index":0,"delta":{"content":"say \"error\" please"}}]}""")]
    [InlineData("""{"error":null,"choices":[{"index":0,"delta":{"content":"fine"}}]}""")]
    [InlineData("""{"choices":[{"index":0,"delta":{"content":""},"logprobs":{"content":[{"token":"error"}]}}]}""")]
    [InlineData("""{"choices":[{"index":0,"content_filter_results":{"error":{"code":"content_filter_error"}}}]}""")]
    [InlineData("[DONE]")]
    public void An_answer_that_mentions_an_error_is_not_one(string data) => StreamErrors.Read(new SseEvent(null, data)).ShouldBeNull();

    [Theory]
    [InlineData(null, """{"error":{"message":"x","type":"BadRequestError","code":400}}""", 400)]
    [InlineData(null, """{"object":"error","message":"x","type":"InternalServerError","code":503}""", 503)]
    [InlineData(null, """{"id":"1","choices":[],"error":{"code":429,"message":"x"}}""", 429)]
    [InlineData(null, """{"error":"CUDA out of memory"}""", 502)]
    [InlineData(null, """{"error":{"type":"invalid_request_error","code":"model_not_found","message":"x"}}""", 404)]
    [InlineData("response.failed", """{"type":"response.failed","response":{"error":{"code":"rate_limit_exceeded","message":"x"}}}""", 429)]
    [InlineData("error", """{"type":"error","code":"server_error","message":"x"}""", 500)]
    [InlineData("error", "not json", 502)]
    public void Error_events_get_the_status_they_stand_for(string? name, string data, int status)
    {
        var failure = StreamErrors.Read(new SseEvent(name, data)).ShouldNotBeNull();
        failure.StatusCode.ShouldBe(status);
    }

    [Fact]
    public async Task With_a_limit_a_silent_stream_is_given_up_and_an_open_one_is_not()
    {
        // The provider answers 200 at once in both cases; only the first event is late.
        var call = Call(TimeSpan.FromMilliseconds(300));
        using var silent = new StreamHandler(TimeSpan.FromSeconds(30), TimeSpan.Zero);
        (await new OpenAICompatibleAdapter(new ProviderHttpClient(silent)).SendAsync(call, Ct)).ShouldBeSameAs(ProviderFailure.Timeout);

        using var pausing = new StreamHandler(TimeSpan.Zero, TimeSpan.FromMilliseconds(900));
        using var stream = (await new OpenAICompatibleAdapter(new ProviderHttpClient(pausing)).SendAsync(call, Ct)).ShouldBeOfType<ProviderStreamResult>();
        (await ReadAsync(stream)).ShouldBe(2);
    }

    [Theory]
    [InlineData(true, "onprem")]
    [InlineData(false, null)]
    public async Task The_limit_applies_only_while_another_provider_can_take_over(bool fallback, string? expected)
    {
        var target = await StreamingAsync(Chunk + "data: [DONE]\n\n", fallback, delay: TimeSpan.FromSeconds(1.5));
        await using var gateway = fixture.Derive(_ => { }, host => host.UseSetting("Gateway:StreamStartTimeout", "00:00:00.300"));
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = new StringContent(new JsonObject
            {
                ["model"] = target.Route, ["stream"] = true, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hi" }),
            }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await fixture.CreateKeyAsync()).Secret);
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "x-fors-provider").ShouldBe(expected ?? target.Name);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(fallback ? "Test answer" : "Half an answer");
    }

    [Fact]
    public async Task Without_a_limit_the_first_event_may_take_longer_than_the_providers_timeout()
    {
        var call = Call(TimeSpan.Zero);
        call.Provider.TimeoutSeconds = 1;
        using var slow = new StreamHandler(TimeSpan.FromMilliseconds(1500), TimeSpan.Zero);
        using var stream = (await new OpenAICompatibleAdapter(new ProviderHttpClient(slow)).SendAsync(call, Ct)).ShouldBeOfType<ProviderStreamResult>();
        (await ReadAsync(stream)).ShouldBe(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20_000)]
    public async Task A_client_that_leaves_before_the_first_event_cancels_the_request(int limitMs)
    {
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        client.CancelAfter(200);
        using var silent = new StreamHandler(TimeSpan.FromSeconds(30), TimeSpan.Zero);
        await Should.ThrowAsync<OperationCanceledException>(() =>
            new AnthropicAdapter(new ProviderHttpClient(silent), TimeProvider.System).SendAsync(Call(TimeSpan.FromMilliseconds(limitMs)), client.Token));
        silent.Closed.ShouldBeTrue(); // the connection is not left open
    }

    private static ProviderCall Call(TimeSpan limit)
    {
        var provider = new ProviderAccount { Name = "p", BaseUrl = "http://upstream/v1", TimeoutSeconds = 30 };
        return new ProviderCall(provider, new ModelDeployment { Name = "m", UpstreamModel = "m" }, GatewayEndpoint.ChatCompletions,
            new JsonObject { ["model"] = "m", ["stream"] = true, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hi" }) },
            true, "key", false, StreamStartTimeout: limit);
    }

    private static async Task<int> ReadAsync(ProviderStreamResult stream)
    {
        var count = 0;
        await foreach (var _ in stream.Events.WithCancellation(Ct))
        {
            count++;
        }

        return count;
    }

    /// <summary>Answers 200 at once, then sends one event after <c>first</c> and another after <c>second</c>.</summary>
    private sealed class StreamHandler(TimeSpan first, TimeSpan second) : HttpMessageHandler
    {
        private readonly SlowStream _stream = new(first, second);
        public bool Closed => _stream.Closed;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(_stream);
            content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class SlowStream(TimeSpan first, TimeSpan second) : Stream
    {
        private int _reads;
        public bool Closed { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = _reads++;
            if (read > 1)
            {
                return 0;
            }

            await Task.Delay(read == 0 ? first : second, cancellationToken);
            return Encoding.UTF8.GetBytes(Chunk, buffer.Span);
        }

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

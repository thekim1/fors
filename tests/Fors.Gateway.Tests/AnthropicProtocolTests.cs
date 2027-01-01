using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using WireMock.Matchers;
using WireMock.ResponseBuilders;
using Request = WireMock.RequestBuilders.Request;
using Response = WireMock.ResponseBuilders.Response;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Requests;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;

namespace Fors.Gateway.Tests;

/// <summary>
/// What of Anthropic's protocol passes through <c>/v1/messages</c> beside the body: headers and the beta query to the provider, and rate limits, retry
/// signals and error codes back. Each provider is a test's own, since a pause or a cooldown outlives the request.
/// </summary>
public sealed class AnthropicProtocolTests(GatewayFixture fixture)
{
    private const string Messages = "/v1/messages";
    private const string CountTokens = "/v1/messages/count_tokens";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Answer = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"Hi"}],"usage":{"input_tokens":10,"output_tokens":2}}""";

    private static readonly string AnswerStream = Sse("message_start", """{"type":"message_start","message":{"id":"msg_1","model":"claude","usage":{"input_tokens":10,"output_tokens":1}}}""")
        + Sse("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":2}}""") + Sse("message_stop", """{"type":"message_stop"}""");

    private static string Sse(string name, string data) => $"event: {name}\ndata: {data}\n\n";

    private static string Error(string type, string message) =>
        new JsonObject { ["type"] = "error", ["error"] = new JsonObject { ["type"] = type, ["message"] = message } }.ToJsonString();

    private static IResponseBuilder Respond(int status, string body, params (string Name, string Value)[] headers) =>
        headers.Aggregate(Response.Create().WithStatusCode(status)
            .WithHeader("Content-Type", body.StartsWith("event:", StringComparison.Ordinal) ? "text/event-stream" : "application/json").WithBody(body),
            (answer, header) => answer.WithHeader(header.Name, header.Value));

    /// <summary>A route to one provider per answer, tried in that order.</summary>
    private async Task<(string Route, string[] Providers)> RouteAsync(params IResponseBuilder[] answers)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var route = new RouteAlias { Name = "test/ant-" + Guid.NewGuid().ToString("N")[..12], Kind = ModelKind.Chat };
        var names = new List<string>();
        foreach (var answer in answers)
        {
            var name = "ant-" + Guid.NewGuid().ToString("N")[..12];
            fixture.Upstream.Given(Request.Create().WithPath("/v1/*").UsingPost().WithBody(new JsonPartialMatcher(new { model = name }))).AtPriority(-5).RespondWith(answer);
            var provider = new ProviderAccount
            {
                Name = name, Type = ProviderType.Anthropic, Residency = DataResidency.OnPrem, BaseUrl = fixture.Upstream.Url + "/v1", AuthMode = ProviderAuthMode.XApiKeyHeader,
                EncryptedCredential = scope.ServiceProvider.GetRequiredService<CredentialProtector>().Protect(fixture.ProviderSecret),
                Capabilities = ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming | ProviderCapabilities.AnthropicMessages,
                TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow,
            };
            var deployment = new ModelDeployment
            {
                Name = name + "/m", UpstreamModel = name, Kind = ModelKind.Chat, ProviderAccount = provider, ProviderAccountId = provider.Id,
                Prices =
                [
                    new ModelPrice
                    {
                        InputPerMillionUsd = 1, CachedInputPerMillionUsd = 0.5m, CacheWriteInputPerMillionUsd = 4, OutputPerMillionUsd = 2,
                        EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1),
                    },
                ],
            };
            db.AddRange(provider, deployment);
            route.Targets.Add(new RouteTarget { ModelDeploymentId = deployment.Id, Priority = names.Count });
            names.Add(name);
        }

        db.Add(route);
        await db.SaveChangesAsync(Ct);
        return (route.Name, [.. names]);
    }

    private static string? Header(HttpResponseMessage response, string name) => response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private async Task<(Uri Address, IDictionary<string, string> Headers)> SentAsync(string provider)
    {
        var request = (await fixture.UpstreamRequestsAsync(e => e.RequestMessage!.Body?.Contains(provider, StringComparison.Ordinal) == true)).ShouldHaveSingleItem().RequestMessage!;
        return (new Uri(request.Url), request.Headers!.ToDictionary(h => h.Key, h => string.Join('|', h.Value), StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(Messages)]
    [InlineData(CountTokens)]
    public async Task Version_known_betas_and_the_beta_query_reach_the_provider_and_nothing_else_does(string endpoint)
    {
        var (route, providers) = await RouteAsync(Respond(200, endpoint == Messages ? Answer : """{"input_tokens":5}"""));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, endpoint + "?beta=true&workspace=other", headers: new Dictionary<string, string>
        {
            ["anthropic-version"] = "2026-10-21",
            ["anthropic-beta"] = "interleaved-thinking-2025-05-14, server-side-fallback-2026-07-01,mcp-client-2026-11-21",
            ["anthropic-workspace-id"] = "wrkspc_other",
            ["anthropic-user-profile-id"] = "uprof_other",
            ["anthropic-dangerous-direct-browser-access"] = "true",
            ["x-api-key"] = "the-clients",
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "x-fors-ignored").ShouldBe("mcp-client-2026-11-21, server-side-fallback-2026-07-01");
        var (address, headers) = await SentAsync(providers[0]);
        address.Query.ShouldBe("?beta=true");
        headers["x-api-key"].ShouldBe(fixture.ProviderSecret);
        headers.Where(h => h.Key.StartsWith("anthropic-", StringComparison.OrdinalIgnoreCase)).Select(h => $"{h.Key.ToLowerInvariant()}: {h.Value}").Order(StringComparer.Ordinal)
            .ShouldBe(["anthropic-beta: interleaved-thinking-2025-05-14", "anthropic-version: 2026-10-21"]);
    }

    [Theory]
    [InlineData("?beta=false", "2023-01-01")] // streams in a format that the usage cannot be read from
    [InlineData("?beta=true&beta=true", "2099-01-01")]
    [InlineData("?beta=true%26x=1", null)]
    public async Task Without_a_known_version_or_query_the_provider_gets_the_usual_request(string query, string? version)
    {
        var (route, providers) = await RouteAsync(Respond(200, Answer));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, Messages + query,
            headers: version is null ? null : new Dictionary<string, string> { ["anthropic-version"] = version });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "x-fors-ignored").ShouldBe(version is null ? null : "anthropic-version");
        var (address, headers) = await SentAsync(providers[0]);
        address.Query.ShouldBeEmpty();
        headers["anthropic-version"].ShouldBe("2023-06-01");
        headers.ShouldNotContainKey("anthropic-beta");
    }

    [Fact]
    public async Task A_key_with_the_permission_may_use_the_betas_of_provider_tools()
    {
        var (route, providers) = await RouteAsync(Respond(200, Answer));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(k => k.AllowProviderTools = true), route, Messages,
            headers: new Dictionary<string, string> { ["anthropic-beta"] = "mcp-client-2026-11-21,files-api-2025-04-14" });

        Header(response, "x-fors-ignored").ShouldBe("files-api-2025-04-14");
        (await SentAsync(providers[0])).Headers["anthropic-beta"].ShouldBe("mcp-client-2026-11-21");
    }

    [Fact]
    public async Task Chat_completions_do_not_pass_anthropic_headers_on()
    {
        var (route, providers) = await RouteAsync(Respond(200, Answer, ("anthropic-ratelimit-requests-remaining", "9")));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, "/v1/chat/completions?beta=true",
            headers: new Dictionary<string, string> { ["anthropic-beta"] = "effort-2025-11-24", ["anthropic-version"] = "2026-10-21" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "anthropic-ratelimit-requests-remaining").ShouldBeNull();
        var (address, headers) = await SentAsync(providers[0]);
        address.Query.ShouldBeEmpty();
        headers["anthropic-version"].ShouldBe("2023-06-01");
        headers.ShouldNotContainKey("anthropic-beta");
    }

    private static readonly (string, string)[] UpstreamHeaders =
    [
        ("anthropic-ratelimit-requests-remaining", "99"), ("anthropic-ratelimit-unified-status", "allowed"), ("x-should-retry", "false"),
        ("anthropic-organization-id", "org-hidden"), ("anthropic-workspace-id", "wrkspc_hidden"), ("Set-Cookie", "session=hidden"), ("x-internal", "hidden"),
    ];

    private static void ShouldHaveOnlyThePassedOnHeaders(HttpResponseMessage response)
    {
        Header(response, "anthropic-ratelimit-requests-remaining").ShouldBe("99");
        Header(response, "anthropic-ratelimit-unified-status").ShouldBe("allowed");
        Header(response, "x-should-retry").ShouldBe("false");
        response.Headers.SelectMany(h => h.Value).ShouldNotContain(v => v.Contains("hidden", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Messages, false)]
    [InlineData(Messages, true)]
    [InlineData(CountTokens, false)]
    public async Task Rate_limits_and_the_retry_signal_come_back_without_the_account(string endpoint, bool stream)
    {
        var (route, _) = await RouteAsync(Respond(200, endpoint == CountTokens ? """{"input_tokens":5}""" : stream ? AnswerStream : Answer, UpstreamHeaders));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, endpoint, stream: stream);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldHaveOnlyThePassedOnHeaders(response);
    }

    [Theory]
    [InlineData(Messages)]
    [InlineData(CountTokens)]
    public async Task A_refusal_has_the_providers_headers_and_error_code(string endpoint)
    {
        const string refusal = """
            {"type":"error","error":{"type":"invalid_request_error","message":"Unexpected value(s) `x` for the `anthropic-beta` header",
              "details":{"error_code":"auto_mode_gateway_check_retired","organization":"org-hidden"}},"request_id":"req_hidden"}
            """;
        var (route, _) = await RouteAsync(Respond(400, refusal, UpstreamHeaders), Respond(200, Answer));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, endpoint,
            headers: new Dictionary<string, string> { ["anthropic-beta"] = "future-2027-01-01" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        ShouldHaveOnlyThePassedOnHeaders(response);
        Header(response, "x-fors-ignored").ShouldBe("future-2027-01-01"); // may be why it was refused
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.ShouldNotContain("hidden");
        var error = JsonNode.Parse(body)!;
        error["type"]!.GetValue<string>().ShouldBe("error");
        error["error"]!["message"]!.GetValue<string>().ShouldBe("Unexpected value(s) `x` for the `anthropic-beta` header");
        error["error"]!["details"]!.ToJsonString().ShouldBe("""{"error_code":"auto_mode_gateway_check_retired"}""");
    }

    [Fact]
    public async Task A_refusal_in_the_first_event_of_a_stream_has_the_headers_too()
    {
        var (route, _) = await RouteAsync(Respond(200, Sse("error", Error("invalid_request_error", "Prompt too long")), UpstreamHeaders));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, Messages, stream: true);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        ShouldHaveOnlyThePassedOnHeaders(response);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_fallback_the_headers_are_those_of_the_provider_that_answered(bool stream)
    {
        var failing = stream
            ? Respond(200, Sse("error", Error("overloaded_error", "Overloaded")), ("anthropic-ratelimit-requests-remaining", "0"), ("anthropic-ratelimit-requests-reset", "soon"))
            : Respond(429, Error("rate_limit_error", "Slow down"), ("anthropic-ratelimit-requests-remaining", "0"), ("anthropic-ratelimit-requests-reset", "soon"),
                ("retry-after", "30"), ("x-should-retry", "true"));
        var (route, providers) = await RouteAsync(failing, Respond(200, stream ? AnswerStream : Answer, ("anthropic-ratelimit-requests-remaining", "42")));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, Messages, stream: stream);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (Header(response, "x-fors-provider"), Header(response, "anthropic-ratelimit-requests-remaining")).ShouldBe((providers[1], "42"));
        new[] { "anthropic-ratelimit-requests-reset", "retry-after", "x-should-retry" }.ShouldAllBe(name => Header(response, name) == null);
    }

    private static IResponseBuilder RateLimited(string? retryAfter, params (string, string)[] headers) =>
        Respond(429, Error("rate_limit_error", "Slow down"), retryAfter is null ? headers : [("retry-after", retryAfter), .. headers]);

    private static readonly IResponseBuilder RejectedKey = Respond(401, Error("authentication_error", "invalid x-api-key"), ("x-should-retry", "true"), ("retry-after", "7"));
    private static readonly IResponseBuilder NoCredit = Respond(400, Error("invalid_request_error", "Your credit balance is too low to access the Anthropic API."), ("retry-after", "7"));

    public static TheoryData<string, IResponseBuilder[], string, string?> AllFailed => new()
    {
        { "rate limited", [RateLimited("30")], "true", "30" },
        { "the shortest wait", [RateLimited("30"), RateLimited("12")], "true", "12" },
        { "one said no time", [RateLimited("30"), RateLimited(null)], "true", null },
        { "told not to", [RateLimited(null, ("x-should-retry", "false"))], "false", null },
        { "rejected key", [RejectedKey], "false", null },
        { "no credit", [NoCredit], "false", null },
        { "rejected key last, after a rate limit", [RateLimited("30"), RejectedKey], "true", "30" },
        { "no credit first, then a rate limit", [NoCredit, RateLimited("30")], "true", "30" },
    };

    [Theory]
    [MemberData(nameof(AllFailed), DisableDiscoveryEnumeration = true)]
    public async Task When_every_provider_failed_a_retry_is_advised_only_if_it_can_help(string name, IResponseBuilder[] answers, string shouldRetry, string? retryAfter)
    {
        var (route, _) = await RouteAsync(answers);
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, Messages);

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway, name);
        (Header(response, "x-should-retry"), Header(response, "retry-after")).ShouldBe((shouldRetry, retryAfter), name);
        Header(response, "anthropic-ratelimit-requests-remaining").ShouldBeNull();
    }

    [Fact]
    public async Task A_paused_provider_that_is_tried_last_does_not_hide_that_a_retry_can_help()
    {
        var (route, providers) = await RouteAsync(RejectedKey, RateLimited("30"));
        var key = await fixture.CreateKeyAsync();
        using (await fixture.SendAsync(key, route, Messages))
        {
        }

        using var response = await fixture.SendAsync(key, route, Messages);

        (await fixture.UsageAsync(response)).ProviderName.ShouldBeOneOf(providers);
        (Header(response, "x-should-retry"), Header(response, "retry-after")).ShouldBe(("true", "30"));
    }

    [Theory]
    [InlineData(Messages, "anthropic/ok", 403, "false")]
    [InlineData(CountTokens, "anthropic/ok", 403, "false")]
    [InlineData(Messages, "no/such-model", 404, "false")]
    [InlineData("/v1/chat/completions", "anthropic/ok", 403, null)]
    public async Task The_gateways_own_refusals_say_whether_to_retry_on_the_anthropic_endpoints(string endpoint, string model, int status, string? shouldRetry)
    {
        var key = await fixture.CreateKeyAsync(k => k.AllowedModels = ["eu/ok"]);
        using var response = await fixture.SendAsync(key, model, endpoint);

        ((int)response.StatusCode, Header(response, "x-should-retry")).ShouldBe((status, shouldRetry));
    }

    [Fact]
    public async Task A_rate_limit_is_worth_a_retry_and_an_empty_budget_is_not()
    {
        var (route, _) = await RouteAsync(Respond(200, Answer));
        var limited = await fixture.CreateKeyAsync(k => k.RequestsPerMinute = 1);
        using (await fixture.SendAsync(limited, route, Messages))
        {
        }

        using var second = await fixture.SendAsync(limited, route, Messages);
        (second.StatusCode, Header(second, "x-should-retry")).ShouldBe((HttpStatusCode.TooManyRequests, "true"));
        Header(second, "retry-after").ShouldNotBeNull();

        var poor = await fixture.CreateKeyAsync();
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, poor.Id, 0.00000001m);
        using var refused = await fixture.SendAsync(poor, route, Messages);
        (refused.StatusCode, Header(refused, "x-should-retry")).ShouldBe((HttpStatusCode.PaymentRequired, "false"));
    }

    /// <summary>A stream as Anthropic sends it when it runs tools: each message_delta has the counts of the whole message so far.</summary>
    private static readonly string SeveralDeltas =
        Sse("message_start", """{"type":"message_start","message":{"id":"msg_1","model":"claude","usage":{"input_tokens":100,"cache_read_input_tokens":1000,"cache_creation_input_tokens":200,"output_tokens":1}}}""")
        + Sse("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Done"}}""")
        + Sse("message_delta", """{"type":"message_delta","delta":{},"usage":{"input_tokens":300,"cache_read_input_tokens":2000,"cache_creation_input_tokens":400,"output_tokens":50,"output_tokens_details":{"thinking_tokens":20}}}""")
        + Sse("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"input_tokens":null,"cache_read_input_tokens":3000,"output_tokens":80}}""")
        + Sse("message_stop", """{"type":"message_stop"}""");

    [Theory]
    [InlineData(Messages)]
    [InlineData("/v1/chat/completions")]
    public async Task Several_message_deltas_are_charged_by_the_last_counts(string endpoint)
    {
        var (route, _) = await RouteAsync(Respond(200, SeveralDeltas));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), route, endpoint, stream: true, includeUsage: endpoint != Messages);
        var body = await response.Content.ReadAsStringAsync(Ct);

        var usage = await fixture.UsageAsync(response);
        (usage.InputTokens, usage.CachedInputTokens, usage.CacheWriteInputTokens, usage.OutputTokens, usage.ReasoningTokens).ShouldBe((3700, 3000, 400, 80, 20));
        usage.CostUsd.ShouldBe((300 * 1m + 3000 * 0.5m + 400 * 4m + 80 * 2m) / 1_000_000m);
        if (endpoint != Messages)
        {
            body.ShouldContain("\"prompt_tokens\":3700");
            body.ShouldContain("\"completion_tokens\":80");
        }
    }

    [Fact]
    public async Task A_policys_temperature_is_left_out_for_the_version_without_sampling()
    {
        var (route, providers) = await RouteAsync(Respond(200, Answer));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            db.ModelDeployments.Single(d => d.UpstreamModel == providers[0]).BaseModel = "claude-sonnet-4-6";
            await db.SaveChangesAsync(Ct);
        }

        var key = await fixture.CreateKeyAsync(k => k.RequestPolicy = new RequestPolicy { Overrides = new Dictionary<string, System.Text.Json.JsonElement> { ["temperature"] = System.Text.Json.JsonSerializer.SerializeToElement(0.2) } });
        using var response = await fixture.SendAsync(key, route, Messages, headers: new Dictionary<string, string> { ["anthropic-version"] = "2026-10-21" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "x-fors-ignored").ShouldBe("temperature");
    }

    [Fact]
    public void A_refusal_that_another_try_cannot_change_says_so()
    {
        GatewayError[] permanent = [GatewayError.AnswerBlocked("x"), GatewayError.NoEligibleProvider(onPremOnly: false), GatewayError.RuleTargetsUnusable("m"), GatewayError.ContentBlocked("x")];
        GatewayError[] passing = [GatewayError.ServiceUnavailable, GatewayError.InternalError, GatewayError.ContentGuardUnavailable, GatewayError.TooManyConcurrentRequests(1)];

        permanent.ShouldAllBe(e => !e.ShouldRetry);
        passing.ShouldAllBe(e => e.ShouldRetry);
    }

    [Theory]
    [InlineData(null, null, "cc", "cc")]
    [InlineData("explicit", null, "cc", "explicit")]
    [InlineData(null, "cache-key", "cc", "cache-key")]
    [InlineData(null, null, null, null)]
    public void Claude_codes_session_keeps_a_conversation_together_when_the_client_names_none(string? session, string? cacheKey, string? claudeCode, string? expected)
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["x-fors-session"] = session;
        http.Request.Headers["x-claude-code-session-id"] = claudeCode;
        var key = new VirtualKey { Name = "k", Prefix = "p", KeyHash = "h" };

        RequestRouting.SessionAffinity(http, new JsonObject { ["prompt_cache_key"] = cacheKey }, key).ShouldBe(expected is null ? null : $"{key.Id:N}:{expected}");
    }
}

using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Gateway.Tests;

public sealed class ProviderTransportTests
{
    [Fact]
    public async Task Production_never_sends_content_or_credentials_to_plain_http_even_on_prem()
    {
        using var handler = new RejectSendHandler();
        using var http = new ProviderHttpClient(handler, requireHttps: true);
        var adapter = new OpenAICompatibleAdapter(http);
        var call = new ProviderCall(
            new ProviderAccount { Name = "test", BaseUrl = "http://onprem/v1", Type = ProviderType.OpenAICompatible },
            new ModelDeployment { Name = "test", UpstreamModel = "test" }, GatewayEndpoint.ChatCompletions,
            new JsonObject { ["model"] = "test" }, false, null, false);
        var failure = (await adapter.SendAsync(call, TestContext.Current.CancellationToken)).ShouldBeOfType<ProviderFailure>();
        failure.Reason.ShouldBe("https_required");
        failure.Kind.ShouldBe(FailureKind.ProviderConfig);
        failure.CanFallBack.ShouldBeTrue();
        failure.CountsAgainstCircuit.ShouldBeFalse();
    }

    [Fact]
    public void Retry_after_is_read_from_milliseconds_seconds_or_a_date()
    {
        var now = new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
        using var ms = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        ms.Headers.TryAddWithoutValidation("retry-after-ms", "1500");
        ms.Headers.TryAddWithoutValidation("Retry-After", "2");
        ProviderTransport.RetryAfter(ms, now).ShouldBe(TimeSpan.FromMilliseconds(1500)); // the precise one wins

        using var seconds = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        seconds.Headers.TryAddWithoutValidation("Retry-After", "30");
        ProviderTransport.RetryAfter(seconds, now).ShouldBe(TimeSpan.FromSeconds(30));

        using var date = new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        date.Headers.TryAddWithoutValidation("Retry-After", now.AddSeconds(45).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        ProviderTransport.RetryAfter(date, now).ShouldBe(TimeSpan.FromSeconds(45));

        using var past = new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        past.Headers.TryAddWithoutValidation("Retry-After", now.AddSeconds(-5).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        ProviderTransport.RetryAfter(past, now).ShouldBeNull();

        using var none = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        none.Headers.TryAddWithoutValidation("retry-after-ms", "soon");
        ProviderTransport.RetryAfter(none, now).ShouldBeNull();
    }

    [Fact]
    public async Task Retry_after_reaches_the_failure()
    {
        using var handler = new StatusHandler(System.Net.HttpStatusCode.TooManyRequests, "12");
        using var http = new ProviderHttpClient(handler);
        var adapter = new OpenAICompatibleAdapter(http);
        var call = new ProviderCall(
            new ProviderAccount { Name = "test", BaseUrl = "https://provider/v1", Type = ProviderType.OpenAICompatible },
            new ModelDeployment { Name = "test", UpstreamModel = "test" }, GatewayEndpoint.ChatCompletions,
            new JsonObject { ["model"] = "test" }, false, null, false);
        var failure = (await adapter.SendAsync(call, TestContext.Current.CancellationToken)).ShouldBeOfType<ProviderFailure>();
        failure.StatusCode.ShouldBe(429);
        failure.Kind.ShouldBe(FailureKind.Transient);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task A_retry_after_date_is_measured_against_the_gateway_clock()
    {
        // A clock far from the real one: measured against DateTimeOffset.UtcNow the date would be long past.
        var time = new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero));
        using var handler = new StatusHandler(System.Net.HttpStatusCode.ServiceUnavailable,
            time.GetUtcNow().AddSeconds(45).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        using var http = new ProviderHttpClient(handler) { Time = time };
        var adapter = new OpenAICompatibleAdapter(http);
        var call = new ProviderCall(
            new ProviderAccount { Name = "test", BaseUrl = "https://provider/v1", Type = ProviderType.OpenAICompatible },
            new ModelDeployment { Name = "test", UpstreamModel = "test" }, GatewayEndpoint.ChatCompletions,
            new JsonObject { ["model"] = "test" }, false, null, false);
        var failure = (await adapter.SendAsync(call, TestContext.Current.CancellationToken)).ShouldBeOfType<ProviderFailure>();
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(45));
    }

    [Fact]
    public void Build_uri_merges_extra_query_with_base_url_query()
    {
        ProviderTransport.BuildUri("https://api.anthropic.com/v1/", "messages", "beta=true").ToString()
            .ShouldBe("https://api.anthropic.com/v1/messages?beta=true");
        ProviderTransport.BuildUri("https://res.services.ai.azure.com/anthropic/v1?api-version=2025-01-01", "messages/count_tokens", "beta=true").ToString()
            .ShouldBe("https://res.services.ai.azure.com/anthropic/v1/messages/count_tokens?api-version=2025-01-01&beta=true");
        ProviderTransport.BuildUri("https://api.anthropic.com/v1", "messages").ToString()
            .ShouldBe("https://api.anthropic.com/v1/messages");
    }

    [Fact]
    public void Provider_auth_forwards_anthropic_headers_without_duplicating_version()
    {
        var anthropic = new ProviderAccount { Name = "a", BaseUrl = "https://api.anthropic.com/v1", Type = ProviderType.Anthropic, AuthMode = ProviderAuthMode.XApiKeyHeader };
        using var withClientVersion = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        ProviderAuth.Apply(withClientVersion, anthropic, "sk-ant", [
            new("anthropic-beta", "interleaved-thinking-2025-05-14, context-1m-2025-08-07"),
            new("anthropic-version", "2026-01-01"),
        ]);
        withClientVersion.Headers.GetValues("x-api-key").ShouldBe(["sk-ant"]);
        withClientVersion.Headers.GetValues("anthropic-beta").ShouldBe(["interleaved-thinking-2025-05-14, context-1m-2025-08-07"]);
        withClientVersion.Headers.GetValues("anthropic-version").ShouldBe(["2026-01-01"]);

        using var defaultVersion = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        ProviderAuth.Apply(defaultVersion, anthropic, "sk-ant", [new("anthropic-beta", "files-api-2025-04-14")]);
        defaultVersion.Headers.GetValues("anthropic-version").ShouldBe(["2023-06-01"]);

        var openai = new ProviderAccount { Name = "o", BaseUrl = "https://api.openai.com/v1", Type = ProviderType.OpenAI, AuthMode = ProviderAuthMode.Bearer };
        using var nonAnthropic = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        ProviderAuth.Apply(nonAnthropic, openai, "sk-oai", [new("anthropic-beta", "ignored")]);
        nonAnthropic.Headers.Contains("anthropic-beta").ShouldBeFalse();
    }

    [Fact]
    public void Anthropic_response_headers_keep_rate_limits_and_retry_signals_only()
    {
        var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        response.Headers.TryAddWithoutValidation("retry-after-ms", "2300");
        response.Headers.TryAddWithoutValidation("X-Should-Retry", "FALSE");
        response.Headers.TryAddWithoutValidation("Anthropic-Ratelimit-Requests-Remaining", "14");
        response.Headers.TryAddWithoutValidation("Anthropic-Ratelimit-Unified-Status", "allowed");
        response.Headers.TryAddWithoutValidation("anthropic-organization-id", "org-secret-id");
        response.Headers.TryAddWithoutValidation("Set-Cookie", "sid=secret");

        var headers = ProviderTransport.AnthropicResponseHeaders(response, now)!;
        headers["retry-after"].ShouldBe("3"); // normalised to integer seconds
        headers["x-should-retry"].ShouldBe("false");
        headers["anthropic-ratelimit-requests-remaining"].ShouldBe("14");
        headers["anthropic-ratelimit-unified-status"].ShouldBe("allowed");
        headers.ContainsKey("anthropic-organization-id").ShouldBeFalse();
        headers.ContainsKey("set-cookie").ShouldBeFalse();
    }

    private sealed class StatusHandler(System.Net.HttpStatusCode status, string retryAfter) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent("""{"error":{"message":"slow down"}}""") };
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
            return Task.FromResult(response);
        }
    }

    private sealed class RejectSendHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Plain HTTP must not be sent");
    }
}

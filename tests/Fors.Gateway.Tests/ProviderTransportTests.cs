using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;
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

    [Theory]
    [InlineData("https://api.anthropic.com/v1/", "https://api.anthropic.com/v1/messages?beta=true")]
    [InlineData("https://res.services.ai.azure.com/anthropic/v1?api-version=2025-01-01", "https://res.services.ai.azure.com/anthropic/v1/messages?api-version=2025-01-01&beta=true")]
    public void An_extra_query_follows_that_of_the_base_url(string baseUrl, string expected) =>
        ProviderTransport.BuildUri(baseUrl, "messages", "beta=true").ToString().ShouldBe(expected);

    [Fact]
    public void Anthropics_answer_headers_are_passed_on_by_name_and_only_when_well_formed()
    {
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
        foreach (var (name, value) in new[]
        {
            ("X-Should-Retry", "FALSE"), ("Anthropic-Ratelimit-Requests-Remaining", "14"), ("anthropic-ratelimit-unified-status", "allowed"),
            ("anthropic-ratelimit-tokens-limit", new string('9', 257)), ("anthropic-ratelimit-tokens-reset", "a\u0001b"), ("anthropic-ratelimit-tokens-remaining", "å"),
            ("anthropic-organization-id", "org"), ("anthropic-workspace-id", "wrkspc"), ("Set-Cookie", "sid=1"), ("x-fors-provider", "other"),
        })
        {
            response.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue();
        }

        AnthropicProtocol.ResponseHeaders(response, TimeSpan.FromMilliseconds(2300))!.OrderBy(h => h.Key, StringComparer.Ordinal).Select(h => $"{h.Key}={h.Value}").ShouldBe(
            ["anthropic-ratelimit-requests-remaining=14", "anthropic-ratelimit-unified-status=allowed", "retry-after=3", "x-should-retry=false"]);
    }

    [Fact]
    public void Without_headers_to_pass_on_there_are_none()
    {
        using var response = new HttpResponseMessage();
        response.Headers.TryAddWithoutValidation("x-should-retry", "maybe");

        AnthropicProtocol.ResponseHeaders(response, null).ShouldBeNull();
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

using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Tests;

/// <summary>
/// What happens after a provider fails for a reason that concerns the whole account, and what is kept of a failed attempt.
/// Each test has its own provider: a pause applies to every model of one, and the gateway is shared.
/// </summary>
public sealed class FailedAttemptTests(GatewayFixture fixture)
{
    private const string Quoted = "secret-words-from-the-prompt";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Target(Guid Provider, Guid Deployment, string Upstream, string Route);

    /// <summary>A provider that answers every request with <paramref name="status"/>, first on a route with <paramref name="fallback"/>.</summary>
    private async Task<Target> FailingAsync(int status, string body, bool fallback = true, ProviderType type = ProviderType.OpenAICompatible, string? retryAfter = null)
    {
        var name = "att-" + Guid.NewGuid().ToString("N")[..12];
        var answer = Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json").WithBody(body);
        fixture.Upstream.Given(Request.Create().WithPath("/v1/*").UsingPost().WithBody(new JsonPartialMatcher(new { model = name })))
            .AtPriority(-5).RespondWith(retryAfter is null ? answer : answer.WithHeader("Retry-After", retryAfter));

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var provider = new ProviderAccount
        {
            Name = name, Type = type, Residency = DataResidency.OnPrem, BaseUrl = fixture.Upstream.Url + "/v1",
            AuthMode = type == ProviderType.Anthropic ? ProviderAuthMode.XApiKeyHeader : ProviderAuthMode.Bearer,
            EncryptedCredential = scope.ServiceProvider.GetRequiredService<CredentialProtector>().Protect("revoked"),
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
        return new Target(provider.Id, deployment.Id, name, route.Name);
    }

    private static string Error(string message, string? code = null, string? type = null) =>
        new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["code"] = code, ["type"] = type } }.ToJsonString();

    private async Task<List<FailedAttempt>> RowsAsync(Guid provider)
    {
        await fixture.Services.GetRequiredService<FailedAttemptRecorder>().FlushAsync(Ct);
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().FailedAttempts.AsNoTracking()
            .Where(f => f.ProviderAccountId == provider).ToListAsync(Ct);
    }

    private async Task<CircuitReason?> PauseAsync(Guid provider) =>
        (await fixture.Services.GetRequiredService<ICircuitBreakerStore>().GetOpenAsync([provider], Ct)).TryGetValue(provider, out var reason) ? reason : null;

    private static string Header(HttpResponseMessage response, string name) => response.Headers.GetValues(name).Single();

    public static TheoryData<int, string, ProviderType, string?, ProviderFailureCause> AccountFailures => new()
    {
        { 401, Error($"Incorrect API key provided. {Quoted}", "invalid_api_key"), ProviderType.OpenAICompatible, null, ProviderFailureCause.CredentialRejected },
        { 402, Error("Insufficient balance"), ProviderType.OpenAICompatible, null, ProviderFailureCause.OutOfCredit },
        // OpenAI's empty account looks like a rate limit, Anthropic's like an invalid request.
        { 429, Error("You exceeded your current quota.", "insufficient_quota", "insufficient_quota"), ProviderType.OpenAICompatible, "20", ProviderFailureCause.OutOfCredit },
        { 400, Error("Your credit balance is too low to access the Anthropic API.", type: "invalid_request_error"), ProviderType.Anthropic, null, ProviderFailureCause.OutOfCredit },
    };

    [Theory]
    [MemberData(nameof(AccountFailures))]
    public async Task A_provider_with_an_unusable_account_is_skipped_after_the_first_failure(int status, string body, ProviderType type, string? retryAfter, ProviderFailureCause cause)
    {
        var target = await FailingAsync(status, body, type: type, retryAfter: retryAfter);
        var key = await fixture.CreateKeyAsync();
        using (var first = await fixture.SendAsync(key, target.Route))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
            (Header(first, "x-fors-provider"), Header(first, "x-fors-fallbacks")).ShouldBe(("onprem", "1"));
        }

        (await PauseAsync(target.Provider)).ShouldBe(cause == ProviderFailureCause.OutOfCredit ? CircuitReason.OutOfCredit : CircuitReason.CredentialRejected);
        using (var second = await fixture.SendAsync(key, target.Route, stream: true))
        {
            second.StatusCode.ShouldBe(HttpStatusCode.OK);
            (Header(second, "x-fors-provider"), Header(second, "x-fors-fallbacks")).ShouldBe(("onprem", "0"));
        }

        var row = (await RowsAsync(target.Provider)).ShouldHaveSingleItem();
        (row.Cause, row.StatusCode, row.Count, row.FollowedCount).ShouldBe((cause, status, 1, 1));
        (row.ProviderName, row.ModelDeploymentId, row.UpstreamModel).ShouldBe((target.Upstream, target.Deployment, target.Upstream));
        // The provider's text may quote the request: neither stored nor logged.
        JsonSerializer.Serialize(row).ShouldNotContain(Quoted);
        fixture.Logs.Text.ShouldNotContain(Quoted);
    }

    [Fact]
    public async Task The_webhook_hears_of_a_rejected_credential_once_and_its_address_is_not_logged()
    {
        const string token = "T0KEN-in-the-webhook-address";
        fixture.Upstream.Given(Request.Create().WithPath("/" + token).UsingPost()).RespondWith(Response.Create().WithStatusCode(200));
        await using var gateway = fixture.Derive(_ => { }, host =>
        {
            host.UseSetting("Gateway:AlertWebhookUrl", $"{fixture.Upstream.Url}/{token}");
            host.UseSetting("Logging:LogLevel:Default", "Trace");
            host.UseSetting("Logging:LogLevel:System.Net.Http.HttpClient", "Trace");
        });
        using var client = gateway.CreateClient();
        var target = await FailingAsync(401, Error($"Incorrect API key provided. {Quoted}", "invalid_api_key"));
        var denied = await FailingAsync(403, Error("Forbidden", "model_not_allowed")); // may concern one model: no alert
        var key = await fixture.CreateKeyAsync();
        foreach (var route in new[] { target.Route, target.Route, denied.Route })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
            {
                Content = JsonContent.Create(new { model = route, messages = new[] { new { role = "user", content = "Test" } } }),
            };
            request.Headers.Authorization = new("Bearer", key.Secret);
            using var response = await client.SendAsync(request, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK); // a fallback answered
        }

        await gateway.Services.GetRequiredService<AlertNotifier>().StopAsync(Ct); // sends what is queued
        var body = fixture.Upstream.LogEntries.Where(e => e.RequestMessage!.Path == "/" + token).ShouldHaveSingleItem().RequestMessage!.Body!;
        var alert = JsonNode.Parse(body)!;
        (alert["type"]!.GetValue<string>(), alert["cause"]!.GetValue<string>(), alert["providerId"]!.GetValue<Guid>())
            .ShouldBe(("provider_account", "credential_rejected", target.Provider));
        body.ShouldNotContain(Quoted);
        fixture.Logs.Text.ShouldNotContain(token);
    }

    [Theory]
    [InlineData(403, "Forbidden", "model_not_allowed", ProviderFailureCause.AccessDenied)]
    [InlineData(404, "The model does not exist", "model_not_found", ProviderFailureCause.ModelNotFound)]
    [InlineData(401, "You have insufficient permissions for this operation. Missing scopes: model.request.", "missing_scope", ProviderFailureCause.AccessDenied)]
    public async Task A_failure_that_may_concern_one_model_falls_back_without_a_pause(int status, string message, string code, ProviderFailureCause cause)
    {
        var target = await FailingAsync(status, Error(message, code));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route, stream: true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (Header(response, "x-fors-provider"), Header(response, "x-fors-fallbacks")).ShouldBe(("onprem", "1"));
        (await PauseAsync(target.Provider)).ShouldBeNull();
        (await RowsAsync(target.Provider)).ShouldHaveSingleItem().Cause.ShouldBe(cause);
    }

    [Fact]
    public async Task A_client_error_that_quotes_an_account_error_pauses_nothing()
    {
        // A client can make a provider repeat its words: they must not take the provider away from everyone.
        var target = await FailingAsync(400, Error("Invalid value 'Your credit balance is too low insufficient_quota invalid_api_key'", "invalid_value", "invalid_request_error"));
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PauseAsync(target.Provider)).ShouldBeNull();
        (await RowsAsync(target.Provider)).ShouldBeEmpty(); // the client's failure, not the provider's
    }

    [Fact]
    public async Task A_paused_provider_is_still_tried_when_there_is_no_other_and_its_last_failure_is_not_counted_as_followed()
    {
        var target = await FailingAsync(401, Error("bad key"), fallback: false);
        var key = await fixture.CreateKeyAsync();
        for (var i = 0; i < 2; i++)
        {
            using var response = await fixture.SendAsync(key, target.Route);
            response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
            (await fixture.UsageAsync(response)).ProviderName.ShouldBe(target.Upstream); // this record shows the failure
        }

        // Two rows when the recorder's own timer writes between the requests.
        var rows = await RowsAsync(target.Provider);
        (rows.Sum(r => r.Count), rows.Sum(r => r.FollowedCount)).ShouldBe((2, 0));
    }

    [Fact]
    public async Task A_retry_of_the_last_provider_counts_the_first_failure_as_followed()
    {
        var target = await FailingAsync(503, Error("busy"), fallback: false);
        using var response = await fixture.SendAsync(await fixture.CreateKeyAsync(), target.Route);
        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        // Two rows when the recorder's own timer writes between the attempts.
        var rows = await RowsAsync(target.Provider);
        rows.ShouldAllBe(r => r.Cause == ProviderFailureCause.ServerError);
        (rows.Sum(r => r.Count), rows.Sum(r => r.FollowedCount)).ShouldBe((2, 1));
    }

    [Fact]
    public async Task Live_sessions_record_the_provider_that_refused_the_handshake()
    {
        var alias = await fixture.CreateRouteAsync("livefail/whisper", "live/whisper");
        using var socket = await fixture.ConnectRealtimeAsync(await fixture.CreateKeyAsync(), alias);
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
        await fixture.Services.GetRequiredService<FailedAttemptRecorder>().FlushAsync(Ct);
        await using var scope = fixture.Services.CreateAsyncScope();
        var deployment = fixture.DeploymentId("livefail/whisper");
        var rows = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().FailedAttempts.Where(f => f.ModelDeploymentId == deployment).ToListAsync(Ct);
        rows.ShouldNotBeEmpty();
        rows.ShouldAllBe(r => r.Cause == ProviderFailureCause.ServerError && r.StatusCode == 503 && r.FollowedCount == r.Count);
    }

    [Fact]
    public async Task Rows_are_bounded_and_kept_until_the_database_answers()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var scopes = new FailingOnce(fixture.Services.GetRequiredService<IServiceScopeFactory>());
        using var recorder = new FailedAttemptRecorder(scopes, fixture.Services.GetRequiredService<GatewayMetrics>(), time, NullLogger<FailedAttemptRecorder>.Instance);
        var provider = new ProviderAccount { Name = "bounded", BaseUrl = "https://provider.test/v1" };
        for (var i = 0; i < FailedAttemptRecorder.MaxBuckets + 50; i++)
        {
            recorder.Record(new ModelDeployment { Name = "m", UpstreamModel = "m", ProviderAccount = provider }, ProviderFailureCause.Timeout, 504, followed: true);
        }

        await recorder.FlushAsync(Ct); // the database is away
        await recorder.FlushAsync(Ct);
        await recorder.FlushAsync(Ct); // nothing left to write

        var rows = await RowsAsync(provider.Id);
        rows.Sum(r => r.Count).ShouldBe(FailedAttemptRecorder.MaxBuckets + 50);
        rows.Count.ShouldBe(FailedAttemptRecorder.MaxBuckets + 1);
        rows.Single(r => r.ModelDeploymentId is null).Count.ShouldBe(50);
    }

    private sealed class FailingOnce(IServiceScopeFactory scopes) : IServiceScopeFactory
    {
        private bool _failed;

        public IServiceScope CreateScope()
        {
            if (_failed)
            {
                return scopes.CreateScope();
            }

            _failed = true;
            throw new InvalidOperationException("The database is away.");
        }
    }

    [Fact]
    public async Task A_pause_keeps_an_operators_decision_and_is_not_shortened_by_later_failures()
    {
        var time = new FakeTimeProvider();
        var circuits = new InMemoryCircuitBreakerStore(time, Microsoft.Extensions.Options.Options.Create(new CircuitBreakerOptions { FailureThreshold = 1 }));
        var (paused, forced) = (Guid.NewGuid(), Guid.NewGuid());
        await circuits.PauseAsync(paused, CircuitReason.OutOfCredit, TimeSpan.FromMinutes(5), Ct);
        await circuits.RecordFailureAsync(paused, Ct); // alone, 30 seconds
        await circuits.SetStateAsync(forced, CircuitState.Open, TimeSpan.FromMinutes(15), Ct);
        await circuits.PauseAsync(forced, CircuitReason.CredentialRejected, TimeSpan.FromMinutes(5), Ct);

        time.Advance(TimeSpan.FromMinutes(4));
        var open = await circuits.GetOpenAsync([paused, forced], Ct);
        (open[paused], open[forced]).ShouldBe((CircuitReason.OutOfCredit, CircuitReason.Operator));
        time.Advance(TimeSpan.FromMinutes(2));
        (await circuits.GetOpenAsync([paused, forced], Ct)).Keys.ShouldBe([forced]);
    }
}

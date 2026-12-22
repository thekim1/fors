using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry;
using OpenTelemetry.Trace;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Tests;

/// <summary>When the webhook is told that a provider's account does not work. That a request leads here: <see cref="FailedAttemptTests"/>.</summary>
public sealed class AccountAlertTests : IAsyncDisposable
{
    private const string Token = "T0KEN-in-the-address";
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly WireMockServer _receiver = WireMockServer.Start();
    private readonly InMemoryCircuitBreakerStore _store;
    private readonly ProviderAccount _provider = new() { Name = "openai", BaseUrl = "https://provider.test/v1", EncryptedCredential = "never-sent" };
    private readonly List<AlertNotifier> _notifiers = [];

    public AccountAlertTests() => _store = new InMemoryCircuitBreakerStore(_time, Options.Create(new CircuitBreakerOptions()));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Answer(HttpStatusCode status)
    {
        _receiver.ResetMappings();
        _receiver.Given(Request.Create().WithPath("/" + Token).UsingPost()).RespondWith(Response.Create().WithStatusCode(status));
    }

    /// <summary>Without a database: names of teams and keys are then not found.</summary>
    private readonly ServiceProvider _services = new ServiceCollection().BuildServiceProvider();

    private async Task<AlertNotifier> StartAsync(AlertWebhookFormat format = AlertWebhookFormat.Json)
    {
        var notifier = new AlertNotifier(new Clients(), _store, _services.GetRequiredService<IServiceScopeFactory>(), _time,
            new Monitor(new GatewayOptions { AlertWebhookUrl = new Uri($"{_receiver.Url}/{Token}"), AlertWebhookFormat = format }),
            NullLogger<AlertNotifier>.Instance);
        await notifier.StartAsync(Ct);
        _notifiers.Add(notifier);
        return notifier;
    }

    /// <summary>The account alerts the receiver got once everything queued has been handled: until a budget alert queued last arrives.</summary>
    private async Task<List<JsonNode>> ReceivedAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var last = _notifiers.Select(_ => Guid.NewGuid()).ToList();
        foreach (var (notifier, id) in _notifiers.Zip(last)) { notifier.Enqueue(new AlertEvent { ScopeId = id }); }
        while (true)
        {
            var bodies = _receiver.LogEntries.Select(e => e.RequestMessage!.Body).OfType<string>().ToList();
            if (last.All(id => bodies.Any(b => b.Contains(id.ToString(), StringComparison.Ordinal))))
            {
                return [.. bodies.Select(b => JsonNode.Parse(b)!).Where(b => b["type"]!.GetValue<string>() == "provider_account")];
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    private async Task<int> CountAfterFailureAsync(ProviderFailureCause cause = ProviderFailureCause.CredentialRejected)
    {
        var notifier = _notifiers.FirstOrDefault() ?? await StartAsync();
        notifier.EnqueueAccountFailure(_provider, cause);
        return (await ReceivedAsync()).Count;
    }

    [Fact]
    public async Task Many_failures_on_several_instances_are_one_alert()
    {
        Answer(HttpStatusCode.OK);
        var (first, second) = (await StartAsync(), await StartAsync());
        Parallel.For(0, 5_000, i => (i % 2 == 0 ? first : second).EnqueueAccountFailure(_provider, ProviderFailureCause.CredentialRejected));

        var alert = (await ReceivedAsync()).ShouldHaveSingleItem();
        alert.AsObject().Select(p => p.Key).ShouldBe(["type", "cause", "providerId", "provider", "occurredAt"]);
        (alert["type"]!.GetValue<string>(), alert["cause"]!.GetValue<string>(), alert["provider"]!.GetValue<string>(), alert["providerId"]!.GetValue<Guid>())
            .ShouldBe(("provider_account", "credential_rejected", "openai", _provider.Id));
        alert["occurredAt"]!.GetValue<DateTimeOffset>().ShouldBe(_time.GetUtcNow());
    }

    [Fact]
    public async Task An_account_that_still_fails_is_told_again_after_a_day_and_another_cause_at_once()
    {
        Answer(HttpStatusCode.OK);
        (await CountAfterFailureAsync()).ShouldBe(1);
        _time.Advance(TimeSpan.FromHours(23));
        (await CountAfterFailureAsync()).ShouldBe(1);
        (await CountAfterFailureAsync(ProviderFailureCause.OutOfCredit)).ShouldBe(2);
        _time.Advance(TimeSpan.FromHours(1));
        (await CountAfterFailureAsync()).ShouldBe(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_credential_or_a_closed_circuit_makes_the_next_failure_news(bool credential)
    {
        Answer(HttpStatusCode.OK);
        (await CountAfterFailureAsync()).ShouldBe(1);
        await (credential ? _store.ClearAccountAlertsAsync(_provider.Id, Ct) : _store.SetStateAsync(_provider.Id, CircuitState.Closed, null, Ct));
        (await CountAfterFailureAsync()).ShouldBe(1); // an instance asks the shared store once a minute
        _time.Advance(TimeSpan.FromMinutes(1));
        (await CountAfterFailureAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task An_alert_the_receiver_refused_is_tried_again_after_a_while()
    {
        Answer(HttpStatusCode.InternalServerError);
        (await CountAfterFailureAsync()).ShouldBe(1);
        Answer(HttpStatusCode.OK);
        _time.Advance(TimeSpan.FromMinutes(14));
        (await CountAfterFailureAsync()).ShouldBe(1);
        _time.Advance(TimeSpan.FromMinutes(1));
        (await CountAfterFailureAsync()).ShouldBe(2);
        _time.Advance(TimeSpan.FromHours(23));
        (await CountAfterFailureAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task The_address_is_not_traced()
    {
        Answer(HttpStatusCode.OK);
        var urls = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var tracing = Sdk.CreateTracerProviderBuilder().AddHttpClientInstrumentation().SetSampler(new AlwaysOnSampler()).AddProcessor(new Collect(urls)).Build();
        using (var client = new HttpClient())
        {
            using var seen = await client.GetAsync($"{_receiver.Url}/seen", Ct);
        }

        (await CountAfterFailureAsync()).ShouldBe(1);
        tracing.ForceFlush();
        urls.ShouldContain(u => u.EndsWith("/seen", StringComparison.Ordinal)); // the collector works
        urls.ShouldNotContain(u => u.Contains(Token, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Accepted, true)] // Teams
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task A_test_alert_tells_how_the_receiver_answered(HttpStatusCode status, bool delivered)
    {
        Answer(status);
        (await (await StartAsync()).SendTestAsync()).ShouldBe(new(true, delivered, (int)status));
        JsonNode.Parse(_receiver.LogEntries.ShouldHaveSingleItem().RequestMessage!.Body!)!["type"]!.GetValue<string>().ShouldBe("test");
    }

    [Fact]
    public async Task A_test_alert_to_a_receiver_that_is_not_there_is_not_delivered()
    {
        var notifier = await StartAsync();
        _receiver.Stop();
        (await notifier.SendTestAsync()).ShouldBe(new(true, false, null));
    }

    [Fact]
    public async Task An_alert_is_written_in_the_chosen_format()
    {
        Answer(HttpStatusCode.OK);
        var notifier = await StartAsync(AlertWebhookFormat.Slack);
        notifier.EnqueueAccountFailure(_provider, ProviderFailureCause.OutOfCredit);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (_receiver.LogEntries.Count == 0) { await Task.Delay(10, timeout.Token); }
        var body = JsonNode.Parse(_receiver.LogEntries.ShouldHaveSingleItem().RequestMessage!.Body!)!;
        body["text"]!.GetValue<string>().ShouldStartWith("*Provider openai is out of credit*\n");
        body["type"].ShouldBeNull();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        foreach (var notifier in _notifiers) { await notifier.StopAsync(CancellationToken.None); }
        _receiver.Dispose();
    }

    private sealed class Collect(System.Collections.Concurrent.ConcurrentBag<string> urls) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data) => urls.Add(data.GetTagItem("url.full")?.ToString() ?? "");
    }

    private sealed class Clients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class Monitor(GatewayOptions value) : IOptionsMonitor<GatewayOptions>
    {
        public GatewayOptions CurrentValue => value;
        public GatewayOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<GatewayOptions, string?> listener) => null;
    }
}

extern alias Gateway;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Fors.Domain;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;
using Fors.TestKit;
using static Fors.IntegrationTests.Outage;

namespace Fors.IntegrationTests;

/// <summary>What still works when a gateway cannot reach Postgres: the table in docs/runbook.md, "When Postgres or Redis is down".</summary>
public sealed class PostgresOutageTests(IntegrationFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_postgres_a_cached_key_keeps_working_past_the_cache_time_and_its_usage_is_written_afterwards()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        // Its own bus: tests running beside this one change keys, which drops every cached key, also this one (see the next test).
        await using var gateway = fixture.GatewayBehind(postgres, redis, ("Gateway:KeyCacheSeconds", "1"), ("Gateway:CatalogCacheSeconds", "1"))
            .WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IInvalidationBus>();
                services.AddSingleton<IInvalidationBus, InMemoryInvalidationBus>();
            }));
        using var admin = await fixture.AdminAsync();
        var (known, unknown) = (await fixture.KeyAsync(admin, requestsPerMinute: 1000), await fixture.KeyAsync(admin));
        using var client = Client(gateway, known.Secret);
        (await SendAsync(client)).Status.ShouldBe(HttpStatusCode.OK);
        var answered = 1;

        postgres.Cut();
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(5);) // more than twice both cache times
        {
            var answer = await SendAsync(client);
            answer.Status.ShouldBe(HttpStatusCode.OK, $"after {watch.Elapsed}: {answer.Code}");
            answered++;
            await Task.Delay(200, Ct);
        }

        (await SendAsync(client)).Took.ShouldBeLessThan(TimeSpan.FromSeconds(1)); // nobody waits for the database
        answered++;
        using (var models = await client.GetAsync("/v1/models", Ct))
        {
            models.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var other = Client(gateway, unknown.Secret);
        ShouldBeUnavailable(await SendAsync(other));
        (await ReadyAsync(gateway)).ShouldBe((HttpStatusCode.OK, "Degraded"));

        postgres.Restore();
        await UntilAsync(async () => (await SendAsync(other)).Status == HttpStatusCode.OK, "the key that was not cached works again");
        await UntilAsync(async () => (await ReadyAsync(gateway)).Text == "Healthy", "ready again");
        await gateway.Services.GetRequiredService<Gateway::Fors.Gateway.Usage.UsageWriter>().FlushAsync(Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await using var scope = fixture.GatewayServices.CreateAsyncScope();
        var usage = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.AsNoTracking().Where(u => u.VirtualKeyId == known.Id).ToListAsync(Ct);
        usage.Count.ShouldBe(answered); // every answer, once
        usage.ShouldAllBe(u => u.Outcome == RequestOutcome.Success && u.CostUsd > 0);
        usage.Select(u => u.RequestId).Distinct().Count().ShouldBe(usage.Count);
    }

    [Fact]
    public async Task Without_postgres_a_revoked_key_stops_working_at_once()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        await using var gateway = fixture.GatewayBehind(postgres, redis);
        using var admin = await fixture.AdminAsync();
        var key = await fixture.KeyAsync(admin);
        using var client = Client(gateway, key.Secret);
        (await SendAsync(client)).Status.ShouldBe(HttpStatusCode.OK);

        postgres.Cut(); // for this gateway; the admin API still reaches it
        await RevokeAsync(admin, key.Id);
        // It cannot be looked up, so it is not known to be revoked, but it is not served from memory either.
        await UntilAsync(async () => (await SendAsync(client)).Status == HttpStatusCode.ServiceUnavailable, "the key is refused");
        postgres.Restore();
        await UntilAsync(async () => (await SendAsync(client)).Status == HttpStatusCode.Unauthorized, "the key is known to be revoked");
    }
}

/// <summary>What still works when a gateway cannot reach Redis (the same table). A class of its own, so it runs beside the one above.</summary>
public sealed class RedisOutageTests(IntegrationFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_redis_requests_are_refused_at_once_and_work_again_when_it_is_back()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        await using var gateway = fixture.GatewayBehind(postgres, redis);
        using var admin = await fixture.AdminAsync();
        var key = await fixture.KeyAsync(admin, requestsPerMinute: 100_000);
        using var client = Client(gateway, key.Secret);
        (await SendAsync(client)).Status.ShouldBe(HttpStatusCode.OK);

        // Under load: every request is answered, with the answer or with the documented refusal.
        var answers = new System.Collections.Concurrent.ConcurrentQueue<Answer>();
        using var stop = new CancellationTokenSource();
        var load = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                answers.Enqueue(await SendAsync(client));
                await Task.Delay(20, Ct);
            }
        }, Ct)).ToArray();
        await Task.Delay(300, Ct);
        redis.Cut();
        await UntilAsync(async () => (await SendAsync(client)).Status == HttpStatusCode.ServiceUnavailable, "requests are refused");
        await Task.Delay(1500, Ct);
        for (var i = 0; i < 5; i++)
        {
            var refused = await SendAsync(client);
            ShouldBeUnavailable(refused);
            refused.Took.ShouldBeLessThan(TimeSpan.FromSeconds(1));
        }

        using var models = await client.GetAsync("/v1/models", Ct);
        models.StatusCode.ShouldBe(HttpStatusCode.OK); // needs no counter
        (await ReadyAsync(gateway)).Status.ShouldBe(HttpStatusCode.ServiceUnavailable);

        redis.Restore();
        await UntilAsync(async () => (await SendAsync(client)).Status == HttpStatusCode.OK, "requests work again");
        await stop.CancelAsync();
        await Task.WhenAll(load);
        answers.Where(a => a.Status != HttpStatusCode.OK).ShouldAllBe(a => a.Status == HttpStatusCode.ServiceUnavailable && a.Code == Unavailable && a.RetryAfter == "5");
        answers.ShouldContain(a => a.Status == HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_revocation_published_while_the_gateway_had_lost_redis_is_noticed_when_it_is_back()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        await using var gateway = fixture.GatewayBehind(postgres, redis, ("Gateway:KeyCacheSeconds", "300"));
        using var admin = await fixture.AdminAsync();
        var key = await fixture.KeyAsync(admin);
        using var client = Client(gateway, key.Secret);
        (await SendAsync(client)).Status.ShouldBe(HttpStatusCode.OK);

        var bus = gateway.Services.GetRequiredService<IInvalidationBus>();
        redis.Cut();
        await UntilAsync(() => Task.FromResult(!bus.IsConnected), "the gateway noticed");
        await RevokeAsync(admin, key.Id);
        // Without Redis the gateway asks the database after a few seconds, long before its cache time (300 s) has passed.
        var keys = gateway.Services.GetRequiredService<Gateway::Fors.Gateway.Authentication.KeyAuthenticator>();
        await UntilAsync(async () => (await keys.FindAsync(key.Secret, Ct))?.IsUsable(DateTimeOffset.UtcNow) != true, "the revocation is read from the database");
        redis.Restore();
        await UntilAsync(async () => (await SendAsync(client)).Status == HttpStatusCode.Unauthorized, "the key is refused");
    }
}

/// <summary>A gateway that starts while Postgres is away.</summary>
public sealed class StartWithoutPostgresTests(IntegrationFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_postgres_at_the_start_a_gateway_is_not_ready()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        postgres.Cut();
        var watch = Stopwatch.StartNew();
        await using var gateway = fixture.GatewayBehind(postgres, redis, ("Aspire:Npgsql:EntityFrameworkCore:PostgreSQL:DisableRetry", "true"));
        (await ReadyAsync(gateway)).ShouldBe((HttpStatusCode.ServiceUnavailable, "Unhealthy"));
        TestContext.Current.SendDiagnosticMessage($"first readiness answer after {watch.Elapsed}");
        postgres.Restore();
        await UntilAsync(async () => (await ReadyAsync(gateway)).Status == HttpStatusCode.OK, "ready once the database is there");
        TestContext.Current.SendDiagnosticMessage($"ready after {watch.Elapsed}");
    }
}

internal static class Outage
{
    internal const string Unavailable = "service_unavailable";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal sealed record Answer(HttpStatusCode Status, string? Code, string? RetryAfter, TimeSpan Took);

    internal static void ShouldBeUnavailable(Answer answer) => (answer.Status, answer.Code, answer.RetryAfter).ShouldBe((HttpStatusCode.ServiceUnavailable, Unavailable, "5"));

    internal static HttpClient Client(WebApplicationFactory<Gateway::Program> gateway, string secret)
    {
        var client = gateway.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        return client;
    }

    internal static async Task<Answer> SendAsync(HttpClient client)
    {
        var watch = Stopwatch.StartNew();
        using var response = await client.PostAsJsonAsync("/v1/chat/completions", new { model = "fors/chat-standard", messages = new[] { new { role = "user", content = "Hej" } }, max_tokens = 32 }, Ct);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct));
        return new Answer(response.StatusCode, (body?["error"] as JsonObject)?["code"]?.GetValue<string>(), response.Headers.RetryAfter?.ToString(), watch.Elapsed);
    }

    internal static async Task<(HttpStatusCode Status, string Text)> ReadyAsync(WebApplicationFactory<Gateway::Program> gateway)
    {
        using var client = gateway.CreateHttpsClient();
        using var response = await client.GetAsync("/health/ready", Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    internal static async Task RevokeAsync(HttpClient admin, Guid key)
    {
        using var revoke = await admin.PostAsync($"/api/keys/{key}/revoke", null, Ct);
        revoke.EnsureSuccessStatusCode();
    }

    internal static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var watch = Stopwatch.StartNew(); !await condition();)
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(40), what);
            await Task.Delay(50, Ct);
        }
    }
}

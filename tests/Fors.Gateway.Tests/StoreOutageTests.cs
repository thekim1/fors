using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using StackExchange.Redis;
using Fors.Domain;
using Fors.Domain.Keys;
using Fors.Gateway.Authentication;
using Fors.Gateway.Budgets;
using Fors.Gateway.Operations;
using Fors.Gateway.Requests;
using Fors.Gateway.Routing;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>The rules for an outage of Postgres or Redis; <c>OutageTests</c> in the integration tests cuts the real connections.</summary>
public sealed class StoreOutageTests(GatewayFixture fixture)
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly Bus _bus = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NpgsqlException Refused => new("refused", new SocketException((int)SocketError.ConnectionRefused));

    [Theory]
    [InlineData(60, true, 59, true)]
    [InlineData(60, true, 61, false)]
    [InlineData(60, false, 2, false)] // a revocation could have been missed
    [InlineData(0, true, 2, false)] // turned off
    public async Task A_cached_key_works_for_a_while_without_the_database(int staleMinutes, bool redisConnected, int minutesLater, bool works)
    {
        var (key, scopes) = (await fixture.CreateKeyAsync(), Scopes());
        using var keys = Keys(scopes, staleMinutes);
        (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();

        (scopes.Failure, _bus.IsConnected) = (Refused, redisConnected);
        _time.Advance(TimeSpan.FromMinutes(minutesLater));
        if (works)
        {
            (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();
            keys.FindCached(key.Secret).ShouldNotBeNull();
        }
        else
        {
            await Should.ThrowAsync<StoreUnavailableException>(() => keys.FindAsync(key.Secret, Ct));
            keys.FindCached(key.Secret).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(6, false)]
    [InlineData(45, false)]
    public async Task While_revocations_cannot_arrive_the_database_is_asked_before_a_cached_key_is_used(int secondsLater, bool stillWorks)
    {
        var (key, scopes) = (await fixture.CreateKeyAsync(), Scopes());
        using var keys = Keys(scopes);
        (await keys.FindAsync(key.Secret, Ct))!.IsUsable(_time.GetUtcNow()).ShouldBeTrue();

        _bus.IsConnected = false;
        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Fors.Infrastructure.Persistence.GatewayDbContext>().VirtualKeys.Where(k => k.Id == key.Id)
                .ExecuteUpdateAsync(k => k.SetProperty(x => x.RevokedAt, _time.GetUtcNow()), Ct);
        }

        _time.Advance(TimeSpan.FromSeconds(secondsLater));
        (keys.FindCached(key.Secret) is not null).ShouldBe(stillWorks);
        var asked = scopes.Asked;
        (await keys.FindAsync(key.Secret, Ct))!.IsUsable(_time.GetUtcNow()).ShouldBe(stillWorks);
        scopes.Asked.ShouldBe(stillWorks ? asked : asked + 1);

        // The answer is good for the next few seconds: a busy key does not cost a query per request.
        (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();
        scopes.Asked.ShouldBe(stillWorks ? asked : asked + 1);
    }

    [Fact]
    public async Task A_revocation_ends_a_cached_key_during_the_outage()
    {
        var (key, scopes) = (await fixture.CreateKeyAsync(), Scopes());
        using var keys = Keys(scopes);
        (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();
        scopes.Failure = Refused;
        _time.Advance(TimeSpan.FromMinutes(5));
        (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();

        await _bus.PublishAsync(InvalidationKind.Keys, Ct);
        await Should.ThrowAsync<StoreUnavailableException>(() => keys.FindAsync(key.Secret, Ct));
        keys.FindCached(key.Secret).ShouldBeNull();
    }

    [Fact]
    public async Task During_the_outage_nobody_waits_and_the_database_is_not_flooded()
    {
        var (key, scopes) = (await fixture.CreateKeyAsync(), Scopes());
        using var keys = Keys(scopes);
        await keys.FindAsync(key.Secret, Ct);
        scopes.Failure = Refused;
        _time.Advance(TimeSpan.FromMinutes(5));
        await keys.FindAsync(key.Secret, Ct); // this one asked, and noted the outage
        var asked = scopes.Asked;
        for (var i = 0; i < 100; i++)
        {
            (await keys.FindAsync(key.Secret, Ct)).ShouldNotBeNull();
        }

        scopes.Asked.ShouldBe(asked);
    }

    [Fact]
    public async Task During_the_outage_one_lookup_at_a_time_tries_the_database_for_all_keys()
    {
        var scopes = Scopes();
        using var keys = Keys(scopes);
        List<string> secrets = [];
        for (var i = 0; i < 5; i++)
        {
            secrets.Add((await fixture.CreateKeyAsync()).Secret);
            await keys.FindAsync(secrets[i], Ct);
        }

        scopes.Failure = Refused;
        _time.Advance(TimeSpan.FromMinutes(5));
        await keys.FindAsync(secrets[0], Ct); // notes the outage
        var asked = scopes.Asked;
        _time.Advance(TimeSpan.FromSeconds(3));
        foreach (var secret in secrets)
        {
            (await keys.FindAsync(secret, Ct)).ShouldNotBeNull();
        }

        await Task.Delay(300, Ct); // lookups run in the background
        scopes.Asked.ShouldBe(asked + 1);
    }

    [Fact]
    public async Task A_first_load_that_fails_goes_on_in_the_background()
    {
        var scopes = Scopes();
        using var catalog = new GatewayCatalog(scopes, new StaticOptions(new GatewayOptions()), _time, _bus, NullLogger<GatewayCatalog>.Instance);
        (scopes.Failure, scopes.FailuresLeft) = (Refused, 1);
        await Should.ThrowAsync<StoreUnavailableException>(() => catalog.GetAsync(Ct));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (!catalog.HasLoaded) // without another request
        {
            await Task.Delay(20, deadline.Token);
        }
    }

    [Fact]
    public async Task A_fault_that_is_not_an_outage_does_not_keep_a_key_alive()
    {
        var (key, scopes) = (await fixture.CreateKeyAsync(), Scopes());
        using var keys = Keys(scopes);
        await keys.FindAsync(key.Secret, Ct);
        scopes.Failure = new NotSupportedException("a bug");
        _time.Advance(TimeSpan.FromMinutes(5));
        await Should.ThrowAsync<NotSupportedException>(() => keys.FindAsync(key.Secret, Ct));
    }

    [Fact]
    public async Task A_change_that_cannot_be_loaded_leaves_the_configuration_from_before_it_until_it_can()
    {
        var scopes = Scopes();
        using var catalog = new GatewayCatalog(scopes, new StaticOptions(new GatewayOptions()), _time, _bus, NullLogger<GatewayCatalog>.Instance);
        scopes.Failure = Refused;
        await Should.ThrowAsync<StoreUnavailableException>(() => catalog.GetAsync(Ct));
        catalog.HasLoaded.ShouldBeFalse();

        scopes.Failure = null;
        var before = await catalog.GetAsync(Ct);
        scopes.Failure = Refused;
        await _bus.PublishAsync(InvalidationKind.Config, Ct);
        (await catalog.GetAsync(Ct)).ShouldBeSameAs(before);
        var asked = scopes.Asked;
        for (var i = 0; i < 100; i++)
        {
            (await catalog.GetAsync(Ct)).ShouldBeSameAs(before);
        }

        scopes.Asked.ShouldBeLessThanOrEqualTo(asked + 1); // the background refresh, which then pauses

        scopes.Failure = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (ReferenceEquals(await catalog.GetAsync(Ct), before))
        {
            await Task.Delay(20, deadline.Token);
        }
    }

    [Theory]
    [InlineData(true, true, HealthStatus.Healthy)]
    [InlineData(false, true, HealthStatus.Degraded)] // still ready: known keys work
    [InlineData(false, false, HealthStatus.Unhealthy)]
    public async Task Without_the_database_a_gateway_is_ready_only_once_it_has_its_configuration(bool database, bool loaded, HealthStatus expected)
    {
        using var catalog = new GatewayCatalog(Scopes(), new StaticOptions(new GatewayOptions()), _time, _bus, NullLogger<GatewayCatalog>.Instance);
        if (loaded)
        {
            await catalog.GetAsync(Ct);
        }

        var readiness = new DatabaseReadiness(new Check(database), catalog);
        (await readiness.CheckHealthAsync(new HealthCheckContext(), Ct)).Status.ShouldBe(expected);
    }

    [Theory]
    [InlineData("/v1/chat/completions", false)]
    [InlineData("/v1/messages", true)]
    public async Task Without_redis_a_request_is_refused_recorded_and_not_blamed_on_a_provider(string path, bool anthropic)
    {
        await using var gateway = fixture.Derive(services =>
        {
            services.RemoveAll<ISharedStoreHealth>();
            services.AddSingleton<ISharedStoreHealth>(new Down());
        });
        var key = await fixture.CreateKeyAsync();
        using var client = gateway.CreateHttpsClient();
        using var response = await SendAsync(client, path, key.Secret);
        await ShouldBeUnavailableAsync(response, anthropic);

        await gateway.Services.GetRequiredService<Fors.Gateway.Usage.UsageWriter>().FlushAsync(Ct);
        var usage = await fixture.UsageForKeyAsync(key.Id);
        (usage.Outcome, usage.StatusCode, usage.ErrorCode, usage.CostUsd, usage.ProviderName).ShouldBe((RequestOutcome.Rejected, 503, GatewayErrorCodes.ServiceUnavailable, 0m, null));
    }

    [Fact]
    public async Task Without_the_database_a_key_that_is_not_cached_is_refused_with_retry_after()
    {
        await using var gateway = fixture.Derive(services =>
        {
            services.RemoveAll<KeyAuthenticator>();
            services.AddSingleton(sp => new KeyAuthenticator(sp.GetRequiredService<VirtualKeyHasher>(), new Breakable(fixture.Services.GetRequiredService<IServiceScopeFactory>()) { Failure = Refused },
                sp.GetRequiredService<IOptionsMonitor<GatewayOptions>>(), _bus, TimeProvider.System, NullLogger<KeyAuthenticator>.Instance));
        });
        using var client = gateway.CreateHttpsClient();
        using var response = await SendAsync(client, "/v1/chat/completions", (await fixture.CreateKeyAsync()).Secret);
        await ShouldBeUnavailableAsync(response, false);
    }

    [Fact]
    public async Task Without_the_database_a_budget_used_for_the_first_time_refuses_and_one_in_use_does_not()
    {
        var scopes = Scopes();
        await using var gateway = fixture.Derive(services =>
        {
            services.RemoveAll<BudgetService>();
            services.AddSingleton(sp => new BudgetService(sp.GetRequiredService<ISpendLedger>(), scopes, sp.GetRequiredService<TimeProvider>()));
        });
        var (used, unused) = (await fixture.CreateKeyAsync(), await fixture.CreateKeyAsync());
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, used.Id, 10);
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, unused.Id, 10);
        using var client = gateway.CreateHttpsClient();
        using (var first = await SendAsync(client, "/v1/chat/completions", used.Secret))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        scopes.Failure = Refused;
        using (var known = await SendAsync(client, "/v1/chat/completions", used.Secret))
        {
            known.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var refused = await SendAsync(client, "/v1/chat/completions", unused.Secret))
        {
            await ShouldBeUnavailableAsync(refused, false);
        }

        scopes.Failure = null;
        using var after = await SendAsync(client, "/v1/chat/completions", unused.Secret);
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public static TheoryData<Exception, bool> Exceptions => new()
    {
        { Refused, true },
        { new InvalidOperationException("likely transient", Refused), true },
        { new DbUpdateException("save", new PostgresException("stopping", "FATAL", "FATAL", PostgresErrorCodes.AdminShutdown)), true },
        { new RedisConnectionException(ConnectionFailureType.SocketFailure, "gone"), true },
        { new RedisTimeoutException("slow", CommandStatus.Unknown), true },
        { new PostgresException("denied", "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege), false },
        { new RedisServerException("NOPERM"), false },
        { new HttpRequestException("a provider", new SocketException((int)SocketError.ConnectionRefused)), false },
        { new TimeoutException(), false },
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public void Only_a_store_that_is_away_is_an_outage(Exception exception, bool outage) => StoreOutage.IsOutage(exception).ShouldBe(outage);

    public static TheoryData<Exception, bool> RedisFailures => new()
    {
        // What a connection that breaks in the middle of a command was seen to throw, besides the library's own exceptions.
        { new InvalidOperationException("Writing is not allowed after writer was completed."), true },
        { new ArgumentOutOfRangeException("bytes"), true },
        { new TaskCanceledException(), true },
        { new RedisConnectionException(ConnectionFailureType.SocketFailure, "gone"), true },
        { new RedisServerException("NOPERM"), false },
        { new RedisCommandException("too many keys"), false },
    };

    [Theory]
    [MemberData(nameof(RedisFailures))]
    public async Task A_Redis_connection_that_breaks_during_a_command_is_an_outage_and_not_a_cancellation(Exception failure, bool outage)
    {
        var thrown = await Should.ThrowAsync<Exception>(Task.FromException<int>(failure).AnsweredAsync());
        StoreOutage.IsOutage(thrown).ShouldBe(outage);
        thrown.ShouldNotBeAssignableTo<OperationCanceledException>(); // else the usage journal's loop would take it for its own stop, and end
        (await Task.FromResult(5).AnsweredAsync()).ShouldBe(5);
    }

    private Breakable Scopes() => new(fixture.Services.GetRequiredService<IServiceScopeFactory>());

    private KeyAuthenticator Keys(IServiceScopeFactory scopes, int staleMinutes = 60) => new(fixture.Services.GetRequiredService<VirtualKeyHasher>(), scopes,
        new StaticOptions(new GatewayOptions { KeyCacheSeconds = 30, KeyStaleMinutes = staleMinutes }), _bus, _time, NullLogger<KeyAuthenticator>.Instance);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("""{"model":"eu/ok","max_tokens":5,"messages":[{"role":"user","content":"Hej"}]}""", Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", secret) },
        };
        return await client.SendAsync(request, Ct);
    }

    private static async Task ShouldBeUnavailableAsync(HttpResponseMessage response, bool anthropic)
    {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["error"]!;
        (response.StatusCode, error["code"]!.GetValue<string>(), error["type"]!.GetValue<string>(), response.Headers.RetryAfter?.ToString())
            .ShouldBe((HttpStatusCode.ServiceUnavailable, GatewayErrorCodes.ServiceUnavailable, anthropic ? "overloaded_error" : "service_unavailable", "5"));
    }

    private sealed class Down : ISharedStoreHealth
    {
        public bool IsDown => true;
    }

    private sealed class Check(bool healthy) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            healthy ? Task.FromResult(HealthCheckResult.Healthy()) : Task.FromException<HealthCheckResult>(Refused);
    }

    private sealed class Bus : IInvalidationBus
    {
        private readonly InMemoryInvalidationBus _inner = new();

        public bool IsConnected { get; set; } = true;

        public Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken) => _inner.PublishAsync(kind, cancellationToken);

        public IDisposable Subscribe(Action<InvalidationKind> handler) => _inner.Subscribe(handler);
    }

    /// <summary>The database, or <see cref="Failure"/> when set, for the next <see cref="FailuresLeft"/> times.</summary>
    private sealed class Breakable(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private int _asked;

        public Exception? Failure { get; set; }

        public int FailuresLeft { get; set; } = int.MaxValue;

        public int Asked => Volatile.Read(ref _asked);

        public IServiceScope CreateScope()
        {
            Interlocked.Increment(ref _asked);
            return Failure is { } failure && FailuresLeft-- > 0 ? throw failure : inner.CreateScope();
        }
    }
}

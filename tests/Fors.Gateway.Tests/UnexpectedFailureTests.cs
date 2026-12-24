using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Requests;
using Fors.Gateway.Routing;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>
/// A failure in any stage after authentication ends in one usage record, nothing reserved and a JSON error; before authentication
/// there is nobody to account, but the client still gets the JSON error.
/// </summary>
public sealed class UnexpectedFailureTests(GatewayFixture fixture)
{
    private const string Chat = "/v1/chat/completions";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>With a rate limit the budget is reserved before routing, without one after it.</summary>
    public static TheoryData<string, bool> Stages()
    {
        var stages = new TheoryData<string, bool>();
        foreach (var stage in new[] { "catalogue", "rate limit", "guard", "routing", "circuits", "reservation", "attempt" })
        {
            stages.Add(stage, true);
            if (stage != "rate limit") // not asked for a key without one
            {
                stages.Add(stage, false);
            }
        }

        return stages;
    }

    [Theory]
    [MemberData(nameof(Stages))]
    public async Task A_failing_stage_leaves_one_record_and_nothing_reserved(string stage, bool rateLimited)
    {
        var fault = new Fault();
        await using var gateway = fixture.Derive(services => Break(services, stage, fault));
        var key = await fixture.CreateKeyAsync(k =>
        {
            k.RequestsPerMinute = rateLimited ? 100 : null;
            k.ContentGuardPolicy = stage == "guard" ? ContentGuardPolicy.Block : ContentGuardPolicy.Off;
        });
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, key.Id, 10);
        using var client = gateway.CreateHttpsClient();
        using (var warm = await client.SendAsync(Request(key), Ct)) // creates the budget's counter
        {
            warm.StatusCode.ShouldBe(HttpStatusCode.OK, await warm.Content.ReadAsStringAsync(Ct));
        }

        var before = (await RecordsAsync(gateway, key.Id, 1)).Sum(r => r.CostUsd);
        fault.Active = true;
        using var response = await client.SendAsync(Request(key), Ct);
        fault.Active = false;

        fault.Hits.ShouldBeGreaterThan(0);
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        await ShouldBeInternalErrorAsync(response);
        var record = (await RecordsAsync(gateway, key.Id, 2)).Single(r => r.RequestId == RequestId(response));
        (record.Outcome, record.StatusCode, record.ErrorCode, record.CostUsd, record.RequestedModel)
            .ShouldBe((RequestOutcome.ProviderError, 500, GatewayErrorCodes.InternalError, 0m, "eu/ok"));
        (await SpentAsync(gateway, key.Id)).ShouldBe((long)(before * 1_000_000));
    }

    [Fact]
    public async Task A_failure_after_admission_frees_the_keys_only_slot()
    {
        var fault = new Fault();
        await using var gateway = fixture.Derive(services => Break(services, "circuits", fault));
        var key = await fixture.CreateKeyAsync(k => k.MaxConcurrentRequests = 1);
        using var client = gateway.CreateHttpsClient();
        fault.Active = true;
        using (var failed = await client.SendAsync(Request(key), Ct))
        {
            failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        }

        fault.Active = false;
        using var next = await client.SendAsync(Request(key), Ct);
        next.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_client_that_leaves_while_the_content_guard_works_is_recorded_and_charged_only_for_an_answer(bool answered)
    {
        var adapter = new WaitingGuard(answered ? 2 : 1);
        await using var gateway = fixture.Derive(services => services.Insert(0, ServiceDescriptor.Singleton<IProviderAdapter>(adapter)));
        var key = await fixture.CreateKeyAsync(k => (k.RequestsPerMinute, k.ContentGuardPolicy) = (100, ContentGuardPolicy.Block));
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, key.Id, 10);
        using var client = gateway.CreateHttpsClient();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var sending = client.SendAsync(Request(key), cancel.Token);
        await adapter.Waiting.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await cancel.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => sending);

        // The provider is paid for the answer the client did not wait for: 1 000 tokens in and 500 out, at $1 and $2 a million.
        var cost = answered ? 0.002m : 0m;
        var record = (await RecordsAsync(gateway, key.Id, 1)).ShouldHaveSingleItem();
        (record.Outcome, record.StatusCode, record.CostUsd).ShouldBe((RequestOutcome.ClientCancelled, 499, cost));
        (await SpentAsync(gateway, key.Id)).ShouldBe((long)(cost * 1_000_000));
    }

    [Theory]
    [InlineData("circuits")]
    [InlineData("reservation")]
    public async Task A_live_session_that_fails_before_it_opens_leaves_one_record_and_nothing_reserved(string stage)
    {
        var fault = new Fault { Active = true };
        await using var gateway = fixture.Derive(services => Break(services, stage, fault));
        var key = await fixture.CreateKeyAsync(k => k.RequestsPerMinute = 100);
        await fixture.AddBudgetAsync(BudgetScope.VirtualKey, key.Id, 10);
        var sockets = gateway.Server.CreateWebSocketClient();
        sockets.ConfigureRequest = request => request.Headers.Authorization = "Bearer " + key.Secret;

        (await Should.ThrowAsync<Exception>(() => sockets.ConnectAsync(new Uri("ws://localhost/v1/realtime?model=live%2Frealtime"), Ct))).Message.ShouldContain("500");

        fault.Hits.ShouldBeGreaterThan(0);
        var record = (await RecordsAsync(gateway, key.Id, 1)).ShouldHaveSingleItem();
        (record.Outcome, record.StatusCode, record.ErrorCode, record.CostUsd).ShouldBe((RequestOutcome.ProviderError, 500, GatewayErrorCodes.InternalError, 0m));
        fault.Active = false;
        (await SpentAsync(gateway, key.Id)).ShouldBe(0);
    }

    [Theory]
    [InlineData("POST", Chat, false)]
    [InlineData("POST", "/v1/messages", true)]
    [InlineData("GET", "/v1/models", false)]
    [InlineData("GET", "/v1/fors/context", false)]
    public async Task A_failure_during_authentication_is_answered_in_the_endpoints_format_and_not_recorded(string method, string path, bool anthropic)
    {
        var fault = new Fault();
        await using var gateway = fixture.Derive(services => Break(services, "keys", fault));
        var key = await fixture.CreateKeyAsync();
        using var client = gateway.CreateHttpsClient();
        using var request = Request(key, path);
        request.Method = new HttpMethod(method);
        fault.Active = true;
        using var response = await client.SendAsync(request, Ct);
        fault.Active = false;

        fault.Hits.ShouldBeGreaterThan(0);
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var body = await ShouldBeInternalErrorAsync(response, anthropic);
        (body["type"]?.GetValue<string>()).ShouldBe(anthropic ? "error" : null);
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        (await RecordsAsync(gateway, key.Id, 0)).ShouldBeEmpty();
    }

    private static HttpRequestMessage Request(TestKey key, string path = Chat) => new(HttpMethod.Post, path)
    {
        Content = new StringContent("""{"model":"eu/ok","messages":[{"role":"user","content":"Hej"}],"max_tokens":2000}""", Encoding.UTF8, "application/json"),
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key.Secret) },
    };

    private static string RequestId(HttpResponseMessage response) => response.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();

    private static async Task<JsonNode> ShouldBeInternalErrorAsync(HttpResponseMessage response, bool anthropic = false)
    {
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        body["error"]!["code"]!.GetValue<string>().ShouldBe(GatewayErrorCodes.InternalError);
        (anthropic ? body : body["error"]!)["request_id"]!.GetValue<string>().ShouldBe(RequestId(response));
        return body;
    }

    /// <summary>The key's records, once there are <paramref name="count"/> (accounting may finish after the answer), and a moment later: no more came.</summary>
    private static async Task<List<UsageRecord>> RecordsAsync(WebApplicationFactory<Program> gateway, Guid keyId, int count)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        while ((await ReadAsync()).Count < count)
        {
            await Task.Delay(20, cts.Token);
        }

        await Task.Delay(100, cts.Token);
        var records = await ReadAsync();
        records.Count.ShouldBe(count);
        return records;

        async Task<List<UsageRecord>> ReadAsync()
        {
            await gateway.Services.GetRequiredService<UsageWriter>().FlushAsync(cts.Token);
            using var scope = gateway.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.AsNoTracking().Where(u => u.VirtualKeyId == keyId).ToListAsync(cts.Token);
        }
    }

    /// <summary>What the budget's counter says is spent or reserved, in micro-USD.</summary>
    private static async Task<long> SpentAsync(WebApplicationFactory<Program> gateway, Guid keyId) =>
        (await gateway.Services.GetRequiredService<ISpendLedger>().GetAsync([SpendCounter.KeyFor(BudgetScope.VirtualKey, keyId, BudgetPeriod.Monthly,
            BudgetPeriods.GetWindow(BudgetPeriod.Monthly, DateTimeOffset.UtcNow).Start)], Ct))[0] ?? 0;

    /// <summary>Makes what <paramref name="stage"/> depends on fail while <paramref name="fault"/> is active.</summary>
    private static void Break(IServiceCollection services, string stage, Fault fault)
    {
        switch (stage)
        {
            case "keys":
                services.ConfigureDbContext<GatewayDbContext>(o => o.AddInterceptors(new FailingTable("VirtualKeys", fault)));
                break;
            case "catalogue":
                services.ConfigureDbContext<GatewayDbContext>(o => o.AddInterceptors(new FailingTable("RouteAliases", fault)));
                break;
            case "rate limit":
                Faulty<IRateLimiter>.Wrap(services, fault, nameof(IRateLimiter.AcquireAsync));
                break;
            case "guard" or "attempt":
                services.Insert(0, ServiceDescriptor.Singleton<IProviderAdapter>(new FailingAdapter(fault)));
                break;
            case "routing":
                Faulty<IRouteResolver>.Wrap(services, fault, nameof(IRouteResolver.Plan));
                break;
            case "circuits":
                Faulty<ICircuitBreakerStore>.Wrap(services, fault);
                break;
            case "reservation":
                Faulty<ISpendLedger>.Wrap(services, fault, nameof(ISpendLedger.ReserveAsync));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage), stage, null);
        }
    }

    private sealed class Fault
    {
        private int _hits;

        public bool Active { get; set; }

        public int Hits => _hits;

        public void Hit() => Interlocked.Increment(ref _hits);
    }

    /// <summary>The registered <typeparamref name="T"/>, whose methods (or only the named one) fail while the fault is active, as when Redis is away.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "DispatchProxy derives from it at run time.")]
    private class Faulty<T> : DispatchProxy
        where T : class
    {
        private T _inner = null!;
        private Fault _fault = null!;
        private string? _method;

        public static void Wrap(IServiceCollection services, Fault fault, string? method = null)
        {
            var registered = services.Last(d => d.ServiceType == typeof(T));
            services.Remove(registered);
            services.AddSingleton(provider =>
            {
                var proxy = Create<T, Faulty<T>>();
                var faulty = (Faulty<T>)(object)proxy;
                (faulty._inner, faulty._fault, faulty._method) =
                    ((T)ActivatorUtilities.CreateInstance(provider, registered.ImplementationType!), fault, method);
                return proxy;
            });
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (!_fault.Active || (_method is not null && _method != targetMethod.Name))
            {
                return targetMethod.Invoke(_inner, args);
            }

            _fault.Hit();
            var failure = new StackExchange.Redis.RedisConnectionException(StackExchange.Redis.ConnectionFailureType.SocketFailure, "simulated");
            return targetMethod.ReturnType switch
            {
                var t when t == typeof(Task) => Task.FromException(failure),
                { IsGenericType: true } t when t.GetGenericTypeDefinition() == typeof(Task<>) =>
                    typeof(Task).GetMethods().Single(m => m is { Name: nameof(Task.FromException), IsGenericMethod: true })
                        .MakeGenericMethod(t.GetGenericArguments()[0]).Invoke(null, [failure]),
                _ => throw failure,
            };
        }
    }

    private sealed class FailingTable(string table, Fault fault) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(System.Data.Common.DbCommand command, CommandEventData eventData,
            InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (fault.Active && command.CommandText.Contains($"FROM \"{table}\"", StringComparison.Ordinal))
            {
                fault.Hit();
                throw new InvalidOperationException("simulated: the database is away");
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>A provider (and guard model) with a bug that shows while the fault is active.</summary>
    private sealed class FailingAdapter(Fault fault) : IProviderAdapter
    {
        public bool CanHandle(ProviderType type) => true;

        public Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
        {
            if (!fault.Active)
            {
                return Task.FromResult<ProviderResult>(new ProviderJsonResult(200, "{}"u8.ToArray(), new TokenUsage(1, 0, 1)));
            }

            fault.Hit();
            throw new NotSupportedException("simulated bug");
        }
    }

    /// <summary>Answers calls until number <paramref name="waitAt"/> to the guard's model, which never answers.</summary>
    private sealed class WaitingGuard(int waitAt) : IProviderAdapter
    {
        private readonly TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _guardCalls;

        public Task Waiting => _waiting.Task;

        public bool CanHandle(ProviderType type) => true;

        public async Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
        {
            if (call.Deployment.Name != "onprem/guard")
            {
                return new ProviderJsonResult(200, """{"choices":[{"message":{"role":"assistant","content":"Hej"}}]}"""u8.ToArray(), new TokenUsage(1000, 0, 500));
            }

            if (Interlocked.Increment(ref _guardCalls) == waitAt)
            {
                _waiting.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return new ProviderJsonResult(200, """{"choices":[{"message":{"role":"assistant","content":"safe"}}]}"""u8.ToArray(), new TokenUsage(1, 0, 1));
        }
    }
}

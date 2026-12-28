using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Budgets;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>
/// Budget alerts. A budget's counter also holds what running requests have reserved, so a request only reports that a level may
/// have been reached, and <see cref="BudgetAlerts"/> adds up what was spent. Every level reached is raised once, and none early.
/// </summary>
public sealed class BudgetAlertsTests(GatewayFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_level_reached_while_other_requests_run_is_raised()
    {
        var provider = new WaitingProvider();
        var sent = new ConcurrentQueue<JsonNode>();
        await using var gateway = Gateway(sent, provider);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 100, [80, 100]);
        await StoreAsync(Record(key, 76.5m, DateTimeOffset.UtcNow));
        using var client = gateway.CreateHttpsClient();

        // Four at once, and 4 USD is reserved for each: the counter is at 92.50 before the first one ends, and above 80 from then on.
        var requests = Enumerable.Range(0, 4).Select(_ => SendAsync(client, key, maxTokens: 2_000_000)).ToArray();
        var answers = new List<Action<decimal>>();
        while (answers.Count < requests.Length)
        {
            answers.Add(await provider.Waiting.ReadAsync(Ct));
        }

        decimal[] costs = [3.9m, 0.1m, 0.1m, 0.1m]; // 80.40 spent after the first
        for (var i = 0; i < costs.Length; i++)
        {
            answers[i](costs[i]);
            await UsageStoredAsync(gateway, key, records: i + 2);
        }

        foreach (var request in requests)
        {
            (await request).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await UntilAsync(() => Task.FromResult(!sent.IsEmpty));
        var alert = (await AlertsAsync(budget)).ShouldHaveSingleItem();
        alert.ThresholdPercent.ShouldBe(80);
        alert.SpentUsd.ShouldBeInRange(80.4m, 80.7m); // not the 92 USD of the counter
        sent.ShouldHaveSingleItem()["spentUsd"]!.GetValue<decimal>().ShouldBe(alert.SpentUsd);
    }

    /// <summary>
    /// Requests that start, end and have their usage stored in a random order, on two instances that share their counters.
    /// Some use more than was reserved for them, and an instance does not know what the other has yet to store.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Every_level_reached_is_raised_once_and_none_early(int seed)
    {
#pragma warning disable CA5394 // Not for security: a fixed seed, so a failure can be repeated.
        var random = new Random(seed);
        using var gateways = new Instances(fixture, 2);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 100, [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 150]);
        var running = new List<(Instance On, BudgetReservation Reservation, decimal Estimate)>();
        var unstored = new List<(Instance On, UsageRecord Record, IReadOnlyList<AlertCandidate> Alerts)>();
        var (spent, hidden, tooEarly) = (0m, 0, 0);

        async Task EndAsync()
        {
            var index = random.Next(running.Count);
            var (on, reservation, estimate) = running[index];
            running.RemoveAt(index);
            var used = decimal.Round(estimate * random.Next(20, 120) / 100, 4);
            var alerts = await on.Budgets.CommitAsync(reservation, used, Ct);
            unstored.Add((on, Record(key, used, gateways.Time.GetUtcNow()), alerts));
            // What looking only at the counter before and after this request would have missed, and raised for nothing.
            hidden += alerts.Count(a => spent < a.ThresholdPercent && spent + used >= a.ThresholdPercent && a.Counter - used >= a.ThresholdPercent);
            tooEarly += alerts.Count(a => spent + used < a.ThresholdPercent);
            spent += used;
        }

        async Task StoreAllAsync()
        {
            await StoreAsync([.. unstored.Select(u => u.Record)]);
            unstored.ForEach(u => u.Alerts.ToList().ForEach(u.On.Alerts.Report));
            unstored.Clear();
        }

        for (var step = 0; step < 150; step++)
        {
            switch (random.Next(5))
            {
                case 0 or 1:
                    var (on, estimate) = (gateways[random.Next(2)], random.Next(1, 600) / 100m);
                    var reservation = await on.Budgets.ReserveAsync([budget], estimate, Ct);
                    if (reservation.Allowed)
                    {
                        running.Add((on, reservation, estimate));
                    }

                    break;
                case 2 when running.Count > 0:
                    await EndAsync();
                    break;
                case 3:
                    await StoreAllAsync();
                    break;
                default:
                    gateways.Time.Advance(TimeSpan.FromSeconds(random.Next(1, 12)));
                    await gateways[random.Next(2)].Alerts.LookAsync(all: false, Ct);
                    break;
            }
        }
#pragma warning restore CA5394

        while (running.Count > 0)
        {
            await EndAsync();
        }

        await StoreAllAsync();
        gateways.Time.Advance(BudgetAlerts.Interval);
        await Task.WhenAll(gateways[0].Alerts.LookAsync(all: false, Ct), gateways[1].Alerts.LookAsync(all: false, Ct));

        var alerts = await AlertsAsync(budget);
        alerts.Select(a => a.ThresholdPercent).ShouldBe(budget.AlertThresholds.Where(t => t <= spent), $"{spent} USD spent");
        alerts.ShouldAllBe(a => a.SpentUsd >= a.ThresholdPercent && a.SpentUsd <= decimal.Round(spent, 2) && a.LimitUsd == 100);
        gateways.Raised.ShouldBe(alerts.Count, "each one is logged and sent by one instance");
        // The run had what it is meant to have.
        spent.ShouldBeGreaterThan(60);
        hidden.ShouldBePositive();
        tooEarly.ShouldBePositive();
    }

    [Fact]
    public async Task Usage_another_instance_stores_later_is_found_without_another_request()
    {
        using var gateways = new Instances(fixture, 2);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [80]);
        (await gateways[1].CommitAsync(budget, 5m)).ShouldBeEmpty(); // not stored yet
        await gateways[0].SpendAsync(key, budget, 4m);

        await gateways[0].Alerts.LookAsync(all: false, Ct);
        (await AlertsAsync(budget)).ShouldBeEmpty(); // the counter is at 9, and 4 is stored

        await StoreAsync(Record(key, 5m, gateways.Time.GetUtcNow()));
        gateways.Time.Advance(BudgetAlerts.Interval - TimeSpan.FromSeconds(1));
        await gateways[0].Alerts.LookAsync(all: false, Ct);
        (await AlertsAsync(budget)).ShouldBeEmpty(); // not on every tick
        gateways.Time.Advance(TimeSpan.FromSeconds(1));
        await gateways[0].Alerts.LookAsync(all: false, Ct);
        (await AlertsAsync(budget)).ShouldHaveSingleItem().SpentUsd.ShouldBe(9m);
    }

    [Fact]
    public async Task A_level_only_the_counter_reaches_is_not_looked_at_forever()
    {
        using var gateways = new Instances(fixture, 1);
        var gateway = gateways[0];
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [80]);
        await gateway.Budgets.ReserveAsync([budget], 1.5m, Ct); // never ends: the instance that ran it is gone
        await gateway.SpendAsync(key, budget, 7m);

        async Task<int> LooksInAsync(TimeSpan duration)
        {
            var before = gateway.Looks;
            for (var end = gateways.Time.GetUtcNow() + duration; gateways.Time.GetUtcNow() < end; gateways.Time.Advance(TimeSpan.FromSeconds(1)))
            {
                (await gateway.Alerts.LookAsync(all: false, Ct)).ShouldBeTrue();
            }

            return gateway.Looks - before;
        }

        (await LooksInAsync(BudgetAlerts.WatchTime)).ShouldBe(60); // one every ten seconds
        await LooksInAsync(BudgetAlerts.Interval * 2);
        (await LooksInAsync(BudgetAlerts.WatchTime)).ShouldBe(0);

        await gateway.SpendAsync(key, budget, 1.2m); // the next request starts it again
        (await LooksInAsync(BudgetAlerts.Interval)).ShouldBe(1);
        (await AlertsAsync(budget)).ShouldHaveSingleItem().SpentUsd.ShouldBe(8.2m);
        (await LooksInAsync(BudgetAlerts.WatchTime)).ShouldBe(0); // no level is left
    }

    [Theory]
    [InlineData("database")]
    [InlineData("shared store")]
    public async Task An_alert_waits_for_a_store_that_does_not_answer(string store)
    {
        using var gateways = new Instances(fixture, 1);
        var gateway = gateways[0];
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [80]);
        await gateway.SpendAsync(key, budget, 8.5m);

        (gateway.DatabaseDown, gateways.Ledger.Down) = (store == "database", store != "database");
        // Longer than a budget is looked at without a new report: once it is full, no request can report it again.
        for (var i = 0; i < 100; i++)
        {
            (await gateway.Alerts.LookAsync(all: false, Ct)).ShouldBeFalse();
            gateways.Time.Advance(BudgetAlerts.Interval);
        }

        (gateway.DatabaseDown, gateways.Ledger.Down) = (false, false);
        (await gateway.Alerts.LookAsync(all: false, Ct)).ShouldBeTrue();
        (await AlertsAsync(budget)).ShouldHaveSingleItem().SpentUsd.ShouldBe(8.5m);
    }

    [Theory]
    [InlineData("a higher limit")]
    [InlineData("another period")]
    [InlineData("turned off")]
    [InlineData("deleted")]
    public async Task A_budget_changed_in_the_meantime_is_judged_as_it_is_now(string change)
    {
        using var gateways = new Instances(fixture, 1);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [80]);
        await gateways[0].SpendAsync(key, budget, 8.5m);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var stored = scope.ServiceProvider.GetRequiredService<GatewayDbContext>().Budgets.Where(b => b.Id == budget.Id);
            (await (change switch
            {
                "a higher limit" => stored.ExecuteUpdateAsync(s => s.SetProperty(b => b.LimitUsd, 20), Ct),
                "another period" => stored.ExecuteUpdateAsync(s => s.SetProperty(b => b.Period, BudgetPeriod.Daily), Ct),
                "turned off" => stored.ExecuteUpdateAsync(s => s.SetProperty(b => b.IsActive, false), Ct),
                _ => stored.ExecuteDeleteAsync(Ct),
            })).ShouldBe(1);
        }

        (await gateways[0].Alerts.LookAsync(all: false, Ct)).ShouldBeTrue();
        (await AlertsAsync(budget)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_raised_level_is_reported_again_first_in_the_next_period()
    {
        using var gateways = new Instances(fixture, 2);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [50, 80], BudgetPeriod.Daily);
        await gateways[0].SpendAsync(key, budget, 6m);
        await gateways[0].Alerts.LookAsync(all: false, Ct);

        (await gateways[0].CommitAsync(budget, 0.1m)).ShouldBeEmpty();
        // The other instance does not know that yet. It raises nothing, and then knows.
        (await gateways[1].SpendAsync(key, budget, 0.1m)).ShouldHaveSingleItem().ThresholdPercent.ShouldBe(50);
        await gateways[1].Alerts.LookAsync(all: false, Ct);
        (await gateways[1].CommitAsync(budget, 0.1m)).ShouldBeEmpty();
        gateways.Raised.ShouldBe(1);

        // Both levels in one request, the next day.
        gateways.Time.Advance(TimeSpan.FromDays(1));
        await gateways[0].SpendAsync(key, budget, 9m);
        await gateways[0].Alerts.LookAsync(all: false, Ct);
        (await AlertsAsync(budget)).Select(a => (a.ThresholdPercent, a.SpentUsd)).ShouldBe([(50, 6m), (50, 9m), (80, 9m)]);
    }

    [Fact]
    public async Task Token_budgets_are_raised_in_tokens()
    {
        using var gateways = new Instances(fixture, 1);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddAsync(new Budget
        {
            Scope = BudgetScope.VirtualKey, ScopeId = key.Id, Unit = BudgetUnit.Tokens, LimitTokens = 1000, AlertThresholds = [80], CreatedAt = DateTimeOffset.UtcNow,
        });
        var reservation = await gateways[0].Budgets.ReserveAsync([budget], 1m, 900, null, Ct);
        var alerts = await gateways[0].Budgets.CommitAsync(reservation, 1m, 850, DataResidency.Eu, Ct);
        var record = Record(key, 1m, gateways.Time.GetUtcNow());
        (record.InputTokens, record.OutputTokens) = (800, 50);
        await StoreAsync(record);
        gateways[0].Alerts.Report(alerts.ShouldHaveSingleItem());

        await gateways[0].Alerts.LookAsync(all: false, Ct);

        var alert = (await AlertsAsync(budget)).ShouldHaveSingleItem();
        (alert.SpentTokens, alert.LimitTokens, alert.SpentUsd, alert.LimitUsd).ShouldBe((850, 1000, 0m, 0m));
    }

    [Fact]
    public async Task Alert_webhook_gets_the_amounts_in_USD_also_when_the_gateway_stops()
    {
        var sent = new ConcurrentQueue<JsonNode>();
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 10, [80]);
        await using (var gateway = Gateway(sent))
        {
            var window = BudgetPeriods.GetWindow(budget.Period, DateTimeOffset.UtcNow);
            await gateway.Services.GetRequiredService<UsageWriter>()
                .EnqueueAsync(new UsageWork(Record(key, 8.5m, DateTimeOffset.UtcNow), [new AlertCandidate(budget, window, 80, 9.7m)]), Ct);
        }

        // Stopped: the usage was stored, the budget looked at and the alert sent, in that order.
        var payload = sent.ShouldHaveSingleItem();
        payload["type"]!.GetValue<string>().ShouldBe("budget_threshold");
        payload["thresholdPercent"]!.GetValue<int>().ShouldBe(80);
        (payload["spentUsd"]!.GetValue<decimal>(), payload["limitUsd"]!.GetValue<decimal>()).ShouldBe((8.5m, 10m));
        payload["spentSek"].ShouldBeNull();
        payload["scopeName"]!.GetValue<string>().ShouldBe("Test key");
    }

    /// <summary>Redis keeps the counters in memory only. The budget must not start over when it restarts while requests run.</summary>
    [Fact]
    public async Task A_budget_holds_when_its_counter_is_lost_while_a_request_runs()
    {
        using var gateways = new Instances(fixture, 1);
        var budgets = gateways[0].Budgets;
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 100, [80]);
        await StoreAsync(Record(key, 90m, gateways.Time.GetUtcNow()));
        var running = await budgets.ReserveAsync([budget], 4m, Ct);

        gateways.Ledger.Restart();
        // Without the counter nobody knows, so the budget is looked at: there may be no request after this one.
        gateways[0].Alerts.Report((await budgets.CommitAsync(running, 1m, Ct)).ShouldHaveSingleItem());
        await StoreAsync(Record(key, 1m, gateways.Time.GetUtcNow()));
        await gateways[0].Alerts.LookAsync(all: false, Ct);
        (await AlertsAsync(budget)).ShouldHaveSingleItem().SpentUsd.ShouldBe(91m);

        (await budgets.ReserveAsync([budget], 10m, Ct)).Allowed.ShouldBeFalse(); // seeded again: 91 is spent
        var next = await budgets.ReserveAsync([budget], 5m, Ct);
        (next.Allowed, next.RemainingUsd).ShouldBe((true, 9m));
        await budgets.CommitAsync(next, 1m, Ct);
        (await gateways.Ledger.GetAsync([next.Checks[0].Counter.Key], Ct)).ShouldBe([92_000_000L]);
    }

    /// <summary>The request that was running ends between two steps of the next one: the counter it leaves for a moment is in the way of the seeding.</summary>
    [Fact]
    public async Task A_counter_that_vanishes_while_it_is_seeded_is_seeded_again()
    {
        using var gateways = new Instances(fixture, 1);
        var key = await fixture.CreateKeyAsync();
        var budget = await AddBudgetAsync(key, 100, [80]);
        await StoreAsync(Record(key, 90m, gateways.Time.GetUtcNow()));

        gateways.Ledger.SeedsInTheWay = 1;
        (await gateways[0].Budgets.ReserveAsync([budget], 4m, Ct)).RemainingUsd.ShouldBe(10m);

        // Not looped on: a request is not kept waiting for a counter that never stays.
        gateways.Ledger.Restart();
        gateways.Ledger.SeedsInTheWay = int.MaxValue;
        (await gateways[0].Budgets.ReserveAsync([budget], 4m, Ct)).RemainingUsd.ShouldBe(100m);
    }

    private WebApplicationFactory<Program> Gateway(ConcurrentQueue<JsonNode> sent, IProviderAdapter? provider = null) => fixture.Derive(services =>
    {
        if (provider is not null)
        {
            services.Insert(0, ServiceDescriptor.Singleton(provider));
        }

        services.PostConfigure<GatewayOptions>(o => o.AlertWebhookUrl = new Uri("https://hooks.test/alerts"));
        services.AddHttpClient(AlertNotifier.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new Webhook(sent));
    });

    private Task<Budget> AddBudgetAsync(TestKey key, decimal limitUsd, List<int> levels, BudgetPeriod period = BudgetPeriod.Monthly) => AddAsync(new Budget
    {
        Scope = BudgetScope.VirtualKey, ScopeId = key.Id, LimitUsd = limitUsd, Period = period, AlertThresholds = levels, CreatedAt = DateTimeOffset.UtcNow,
    });

    private async Task<Budget> AddAsync(Budget budget)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.Budgets.Add(budget);
        await db.SaveChangesAsync(Ct);
        return budget;
    }

    private async Task StoreAsync(params UsageRecord[] records)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().CopyUsageRecordsAsync(records, Ct);
    }

    private async Task<List<AlertEvent>> AlertsAsync(Budget budget)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AlertEvents.AsNoTracking().Where(a => a.BudgetId == budget.Id)
            .OrderBy(a => a.PeriodStart).ThenBy(a => a.ThresholdPercent).ToListAsync(Ct);
    }

    private UsageRecord Record(TestKey key, decimal costUsd, DateTimeOffset at) => new()
    {
        RequestId = Guid.NewGuid().ToString("N"), VirtualKeyId = key.Id, TeamId = key.TeamId, DepartmentId = fixture.DepartmentId,
        Timestamp = at, RequestedModel = "test", StatusCode = 200, CostUsd = costUsd,
    };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, TestKey key, int maxTokens)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = new StringContent($$"""{"model":"eu/ok","messages":[{"role":"user","content":"Test"}],"max_tokens":{{maxTokens}}}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        return await client.SendAsync(request, Ct);
    }

    private static Task UsageStoredAsync(WebApplicationFactory<Program> gateway, TestKey key, int records) => UntilAsync(async () =>
    {
        await gateway.Services.GetRequiredService<UsageWriter>().FlushAsync(Ct);
        await using var scope = gateway.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.CountAsync(u => u.VirtualKeyId == key.Id, Ct) == records;
    });

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!await condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>Budget services with their alert loops, as in gateways that share Redis and the database. The test says when a loop looks.</summary>
    private sealed class Instances : IDisposable
    {
        private readonly CapturingLoggerProvider _logs = new();
        private readonly LoggerFactory _loggers;
        private readonly Instance[] _all;

        public Instances(GatewayFixture fixture, int count)
        {
            _loggers = new LoggerFactory([_logs]);
            _all = [.. Enumerable.Range(0, count).Select(_ => new Instance(fixture, this, _loggers.CreateLogger<BudgetAlerts>()))];
        }

        /// <summary>In the middle of a month and a day.</summary>
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));

        public UnstableLedger Ledger { get; } = new();

        public Instance this[int index] => _all[index];

        /// <summary>How many alerts were logged, which goes with sending them.</summary>
        public int Raised => _logs.Entries.Count(e => e.Message.StartsWith("Budget alert: ", StringComparison.Ordinal));

        public void Dispose()
        {
            Array.ForEach(_all, i => i.Dispose());
            _loggers.Dispose();
            _logs.Dispose();
        }
    }

    private sealed class Instance : IServiceScopeFactory, IDisposable
    {
        private readonly GatewayFixture _fixture;
        private readonly Instances _instances;

        public Instance(GatewayFixture fixture, Instances instances, ILogger<BudgetAlerts> logger)
        {
            (_fixture, _instances) = (fixture, instances);
            Budgets = new BudgetService(instances.Ledger, fixture.Services.GetRequiredService<IServiceScopeFactory>(), instances.Time);
            Alerts = new BudgetAlerts(Budgets, this, fixture.Services.GetRequiredService<AlertNotifier>(), instances.Time, logger);
        }

        public BudgetService Budgets { get; }

        public BudgetAlerts Alerts { get; }

        /// <summary>How often the loop went to the database.</summary>
        public int Looks { get; private set; }

        public bool DatabaseDown { get; set; }

        /// <summary>A whole request, up to the point where its usage is to be stored.</summary>
        public async Task<IReadOnlyList<AlertCandidate>> CommitAsync(Budget budget, decimal costUsd) =>
            await Budgets.CommitAsync(await Budgets.ReserveAsync([budget], costUsd, Ct), costUsd, Ct);

        /// <summary>A whole request, its usage stored.</summary>
        public async Task<IReadOnlyList<AlertCandidate>> SpendAsync(TestKey key, Budget budget, decimal costUsd)
        {
            var alerts = await CommitAsync(budget, costUsd);
            await using var scope = _fixture.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().CopyUsageRecordsAsync([new UsageRecord
            {
                RequestId = Guid.NewGuid().ToString("N"), VirtualKeyId = key.Id, TeamId = key.TeamId, DepartmentId = _fixture.DepartmentId,
                Timestamp = _instances.Time.GetUtcNow(), RequestedModel = "test", StatusCode = 200, CostUsd = costUsd,
            }], Ct);
            alerts.ToList().ForEach(Alerts.Report);
            return alerts;
        }

        public IServiceScope CreateScope()
        {
            Looks++;
            return DatabaseDown ? throw new InvalidOperationException("Simulated database outage") : _fixture.Services.CreateScope();
        }

        public void Dispose() => Alerts.Dispose();
    }

    /// <summary>The in-memory ledger, whose counters can be lost and which can stop answering, like Redis.</summary>
    private sealed class UnstableLedger : ISpendLedger
    {
        private InMemorySpendLedger _inner = new();

        public bool Down { get; set; }

        /// <summary>How many seedings find a counter that is then taken away.</summary>
        public int SeedsInTheWay { get; set; }

        private InMemorySpendLedger Inner => Down ? throw new StoreUnavailableException("Simulated outage", new TimeoutException()) : _inner;

        public void Restart() => _inner = new InMemorySpendLedger();

        public Task<IReadOnlyList<long?>> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken) => Inner.GetAsync(keys, cancellationToken);

        public Task InitializeAsync(string key, long valueMicroUsd, TimeSpan timeToLive, CancellationToken cancellationToken) =>
            SeedsInTheWay-- > 0 ? Task.CompletedTask : Inner.InitializeAsync(key, valueMicroUsd, timeToLive, cancellationToken);

        public Task ForgetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken) => Inner.ForgetAsync(keys, cancellationToken);

        public Task<SpendReservation> ReserveAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero, CancellationToken cancellationToken) =>
            Inner.ReserveAsync(counters, amounts, missingAsZero, cancellationToken);

        public Task<IReadOnlyList<long?>> ReconcileAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> reserved, IReadOnlyList<long> used, CancellationToken cancellationToken) =>
            Inner.ReconcileAsync(counters, reserved, used, cancellationToken);
    }

    /// <summary>A provider that answers when the test says so, with an answer of the cost the test says (output tokens at 2 USD per million).</summary>
    private sealed class WaitingProvider : IProviderAdapter
    {
        private readonly Channel<Action<decimal>> _waiting = Channel.CreateUnbounded<Action<decimal>>();

        public ChannelReader<Action<decimal>> Waiting => _waiting.Reader;

        public bool CanHandle(ProviderType type) => true;

        public async Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
        {
            var answer = new TaskCompletionSource<decimal>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _waiting.Writer.WriteAsync(answer.SetResult, cancellationToken);
            var cost = await answer.Task.WaitAsync(cancellationToken);
            return new ProviderJsonResult(200, "{}"u8.ToArray(), new TokenUsage(0, 0, (long)(cost * 500_000)));
        }
    }

    private sealed class Webhook(ConcurrentQueue<JsonNode> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Enqueue(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}

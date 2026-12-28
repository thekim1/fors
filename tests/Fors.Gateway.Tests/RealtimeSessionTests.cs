using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Budgets;
using Fors.Gateway.Realtime;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Tests;

/// <summary>The periodic check of a live session: its longest time, and the budget it reserves on the way.</summary>
public sealed class RealtimeSessionTests(GatewayFixture fixture)
{
    private static readonly RealtimeOptions Settings = new() { MaxSessionMinutes = 10, BudgetCheckSeconds = 30, ReserveMinutes = 1 };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_session_ends_when_it_reaches_its_longest_time()
    {
        var session = await SessionAsync(new InMemorySpendLedger(), limitUsd: null);

        _time.Advance(TimeSpan.FromMinutes(9));
        (await session.CheckAsync(Ct)).ShouldBeNull();
        _time.Advance(TimeSpan.FromMinutes(1));
        var stop = (await session.CheckAsync(Ct)).ShouldNotBeNull();

        (stop.Reason, stop.CloseStatus).ShouldBe((RealtimeEndReason.TimeLimit, WebSocketCloseStatus.NormalClosure));
    }

    [Fact]
    public async Task A_session_reserves_more_as_it_runs_and_ends_when_the_budget_has_no_room()
    {
        // 1 USD per minute and one minute reserved at a time, of a budget of 2.5 USD.
        var session = await SessionAsync(new InMemorySpendLedger(), limitUsd: 2.5m);

        (await session.CheckAsync(Ct)).ShouldBeNull();
        session.Budget.Extra.ShouldBeEmpty(); // the minute reserved at connect is enough for now

        session.Meter.AddAudio(40 * RealtimeMeter.DefaultBytesPerSecond);
        (await session.CheckAsync(Ct)).ShouldBeNull();
        session.Budget.Extra.Count.ShouldBe(1); // 40 s, and 30 s until the next check
        (await session.CheckAsync(Ct)).ShouldBeNull();
        session.Budget.Extra.Count.ShouldBe(1);

        session.Meter.AddAudio(60 * RealtimeMeter.DefaultBytesPerSecond);
        var stop = (await session.CheckAsync(Ct)).ShouldNotBeNull();
        (stop.Reason, stop.Error.Code, stop.CloseStatus).ShouldBe((RealtimeEndReason.BudgetExceeded, GatewayErrorCodes.BudgetExceeded, WebSocketCloseStatus.PolicyViolation));
        session.Budget.Extra.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_session_goes_on_while_the_budget_store_does_not_answer()
    {
        var ledger = new FailingLedger();
        var session = await SessionAsync(ledger, limitUsd: 100m);
        session.Meter.AddAudio(50 * RealtimeMeter.DefaultBytesPerSecond);

        ledger.Fails = true;
        (await session.CheckAsync(Ct)).ShouldBeNull();
        session.Budget.Extra.ShouldBeEmpty();
        ledger.Fails = false;
        (await session.CheckAsync(Ct)).ShouldBeNull();
        session.Budget.Extra.Count.ShouldBe(1);
    }

    private async Task<RealtimeSession> SessionAsync(ISpendLedger ledger, decimal? limitUsd)
    {
        var budgets = new BudgetService(ledger, fixture.Services.GetRequiredService<IServiceScopeFactory>(), _time);
        Budget[] applicable = limitUsd is { } limit ? [new() { Scope = BudgetScope.Team, ScopeId = Guid.NewGuid(), LimitUsd = limit, Period = BudgetPeriod.Monthly }] : [];
        var price = new ModelPrice { AudioPerMinuteUsd = 1m };
        var deployment = new ModelDeployment { Name = "p/live", UpstreamModel = "live", Kind = ModelKind.Realtime };
        var first = CostCalculator.Calculate(SessionBudget.Block(Settings), price);
        var reservation = new SessionReservation(await budgets.ReserveAsync(applicable, first, Ct), applicable, first);
        return new RealtimeSession(new RequestState("r", GatewayEndpoint.Realtime, 0), new VirtualKey { Name = "k", Prefix = "p", KeyHash = "h" }, deployment, price,
            new RealtimeEventPolicy(deployment, _ => null, PiiPolicy.Off, onPrem: false),
            new SessionBudget(budgets, reservation, price, DataResidency.Eu, Settings, "r", NullLogger.Instance), Settings, _time);
    }

    private sealed class FailingLedger : ISpendLedger
    {
        private readonly InMemorySpendLedger _inner = new();

        public bool Fails { get; set; }

        public Task<IReadOnlyList<long?>> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken) => _inner.GetAsync(keys, cancellationToken);

        public Task InitializeAsync(string key, long valueMicroUsd, TimeSpan timeToLive, CancellationToken cancellationToken) =>
            _inner.InitializeAsync(key, valueMicroUsd, timeToLive, cancellationToken);

        public Task ForgetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken) => _inner.ForgetAsync(keys, cancellationToken);

        public Task<SpendReservation> ReserveAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero, CancellationToken cancellationToken) =>
            Fails ? throw new TimeoutException("The store does not answer.") : _inner.ReserveAsync(counters, amounts, missingAsZero, cancellationToken);

        public Task<IReadOnlyList<long?>> ReconcileAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> reserved, IReadOnlyList<long> used, CancellationToken cancellationToken) =>
            _inner.ReconcileAsync(counters, reserved, used, cancellationToken);
    }
}

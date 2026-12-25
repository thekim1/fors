extern alias Gateway;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.TestKit;
using static Fors.IntegrationTests.Outage;

namespace Fors.IntegrationTests;

/// <summary>Two gateways on one Redis and one database, as in production: what both spend counts towards the budget, and each level is raised once.</summary>
public sealed class BudgetAlertTests(IntegrationFixture fixture)
{
    private const decimal CostPerImage = 0.04m;
    private const int Requests = 45;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Requests_on_two_gateways_at_the_same_time_raise_each_level_reached_once()
    {
        await using var postgres = fixture.PostgresProxy();
        await using var redis = fixture.RedisProxy();
        await using var second = fixture.GatewayBehind(postgres, redis);
        using var admin = await fixture.AdminAsync();
        var key = await fixture.KeyAsync(admin, requestsPerMinute: 1000);
        await TestClock.InOneRateLimitMinuteAsync();
        using var created = await admin.PostAsJsonAsync("/api/budgets", new
        {
            scope = "VirtualKey", scopeId = key.Id, limitUsd = 2, period = "Monthly", alertThresholds = new[] { 50, 80, 100 }, isActive = true,
        }, Ct);
        var budget = (await IntegrationFixture.ReadAsync(created))["id"]!.GetValue<Guid>();
        using var one = fixture.GatewayClient(key.Secret);
        using var other = Client(second, key.Secret);

        var answers = await Task.WhenAll(Enumerable.Range(0, Requests).Select(async i =>
        {
            using var response = await (i % 2 == 0 ? one : other).PostAsJsonAsync("/v1/images/generations", new { model = "fake-eu/image-eu", prompt = "En röd stuga", n = 1 }, Ct);
            return response.StatusCode == HttpStatusCode.OK ? null : await response.Content.ReadAsStringAsync(Ct);
        }));

        answers.Where(error => error is not null).ShouldBeEmpty();
        List<AlertEvent> alerts = [];
        await UntilAsync(async () =>
        {
            await using var scope = fixture.GatewayServices.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            alerts = await db.AlertEvents.AsNoTracking().Where(a => a.BudgetId == budget).OrderBy(a => a.ThresholdPercent).ToListAsync(Ct);
            return alerts.Count >= 2;
        }, "both alerts are stored");
        alerts.Select(a => a.ThresholdPercent).ShouldBe([50, 80]);
        alerts.ShouldAllBe(a => a.SpentUsd >= a.ThresholdPercent * a.LimitUsd / 100 && a.SpentUsd <= Requests * CostPerImage); // 1.80 of 2.00
    }
}

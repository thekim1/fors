using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Auditing;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>Filling in the cost of requests that were recorded before their model had a price.</summary>
public sealed class MissingCostTests(AdminFixture fixture)
{
    private static readonly DateTimeOffset Priced = new(2026, 11, 10, 0, 0, 0, TimeSpan.Zero);
    private const string Period = "from=2026-11-01T00:00:00Z&to=2026-12-01T00:00:00Z";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, 401)]
    [InlineData("viewer", 403)]
    [InlineData("department-admin", 403)]
    public async Task Only_gateway_admins_see_or_fill_in_missing_costs(string? role, int status)
    {
        using var client = await fixture.ClientAsync(role);
        using var read = await client.GetAsync("/api/usage/missing-costs", Ct);
        ((int)read.StatusCode).ShouldBe(status);
        using var write = await client.PostAsJsonAsync("/api/usage/missing-costs", new { modelIds = new[] { Guid.NewGuid() } }, Ct);
        ((int)write.StatusCode).ShouldBe(status);
    }

    [Fact]
    public async Task Models_must_be_chosen()
    {
        using var client = await fixture.ClientAsync();
        foreach (var body in new object[] { new { }, new { modelIds = Array.Empty<Guid>() } })
        {
            using var response = await client.PostAsJsonAsync("/api/usage/missing-costs", body, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Fills_in_free_requests_at_the_price_then_or_the_first_price_and_nothing_else()
    {
        var model = await ModelAsync(
            new ModelPrice { EffectiveFrom = Priced, InputPerMillionUsd = 1, CachedInputPerMillionUsd = 0.1m, CacheWriteInputPerMillionUsd = 1.25m, OutputPerMillionUsd = 2 },
            new ModelPrice { EffectiveFrom = Priced.AddDays(10), InputPerMillionUsd = 10, CachedInputPerMillionUsd = 1, OutputPerMillionUsd = 20 },
            new ModelPrice { EffectiveFrom = DateTimeOffset.UtcNow.AddDays(30), InputPerMillionUsd = 1000, OutputPerMillionUsd = 1000 }); // planned
        var before = Record(model, Priced.AddDays(-5));
        before.CachedInputTokens = 200_000;
        before.CacheWriteInputTokens = 400_000;
        var during = Record(model, Priced.AddDays(1));
        var later = Record(model, Priced.AddDays(11));
        var charged = Record(model, Priced.AddDays(-4));
        charged.CostUsd = 0.5m;
        var outside = Record(model, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var counted = Record(model, Priced.AddDays(1));
        counted.Endpoint = GatewayEndpoint.AnthropicCountTokens;
        var live = Record(model, Priced.AddDays(1));
        live.Endpoint = GatewayEndpoint.Realtime;
        var refused = Record(model, Priced.AddDays(1));
        (refused.InputTokens, refused.OutputTokens) = (0, 0);
        await SaveAsync(before, during, later, charged, outside, counted, live, refused);

        using var client = await fixture.ClientAsync();
        // 0.4 M × 1 + 0.2 M × 0.1 + 0.4 M × 1.25 + 1 M × 2 = 2.92; 3; 30.
        var found = (await PreviewAsync(client, model)).ShouldNotBeNull();
        found["requests"]!.GetValue<long>().ShouldBe(3);
        found["beforeFirstPrice"]!.GetValue<long>().ShouldBe(1);
        found["costUsd"]!.GetValue<decimal>().ShouldBe(35.92m);
        (await CostsAsync(before, during, later)).ShouldBe([0m, 0m, 0m]); // a preview changes nothing

        var filled = await FillAsync(client, model);
        (filled["requests"]!.GetValue<long>(), filled["costUsd"]!.GetValue<decimal>(), filled["more"]!.GetValue<bool>()).ShouldBe((3L, 35.92m, false));
        (await CostsAsync(before, during, later, charged, outside, counted, live, refused)).ShouldBe([2.92m, 3m, 30m, 0.5m, 0m, 0m, 0m, 0m]);

        using (var scope = fixture.Services.CreateScope())
        {
            var entry = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AuditLog.AsNoTracking()
                .Where(a => a.EntityType == AuditEntities.Usage && a.Action == AuditActions.Price && a.Details!.Contains(model.Name)).SingleAsync(Ct);
            entry.Details!.ShouldContain("35.92");
        }

        // Nothing is left, and a second run neither changes a cost nor writes an audit entry.
        (await PreviewAsync(client, model)).ShouldBeNull();
        (await FillAsync(client, model))["requests"]!.GetValue<long>().ShouldBe(0);
    }

    [Fact]
    public async Task Models_without_a_charging_price_are_left_out()
    {
        var free = await ModelAsync(new ModelPrice { EffectiveFrom = Priced });
        var planned = await ModelAsync(new ModelPrice { EffectiveFrom = DateTimeOffset.UtcNow.AddDays(30), InputPerMillionUsd = 1 });
        var became = await ModelAsync(new ModelPrice { EffectiveFrom = Priced }, new ModelPrice { EffectiveFrom = Priced.AddDays(10), InputPerMillionUsd = 1 });
        UsageRecord[] records = [Record(free, Priced.AddDays(1)), Record(planned, Priced.AddDays(1)), Record(became, Priced.AddDays(1)), Record(became, Priced.AddDays(-1))];
        await SaveAsync(records);

        using var client = await fixture.ClientAsync();
        foreach (var model in new[] { free, planned, became })
        {
            (await PreviewAsync(client, model)).ShouldBeNull();
            (await FillAsync(client, model))["requests"]!.GetValue<long>().ShouldBe(0);
        }

        (await CostsAsync(records)).ShouldAllBe(c => c == 0); // a price of 0 was a price
    }

    [Fact]
    public async Task Every_request_is_filled_in_across_batches_with_the_same_time()
    {
        var model = await ModelAsync(new ModelPrice { EffectiveFrom = Priced, InputPerMillionUsd = 1 });
        await SaveAsync([.. Enumerable.Range(0, 12_000).Select(i => Record(model, Priced.AddSeconds(i / 6_000)))]);

        using var client = await fixture.ClientAsync();
        (await PreviewAsync(client, model))!["requests"]!.GetValue<long>().ShouldBe(12_000);
        (await FillAsync(client, model))["costUsd"]!.GetValue<decimal>().ShouldBe(12_000m);
        (await PreviewAsync(client, model)).ShouldBeNull();
    }

    private async Task<ModelDeployment> ModelAsync(params ModelPrice[] prices)
    {
        var name = "missing-" + Guid.NewGuid().ToString("N");
        var provider = new ProviderAccount { Name = name, Type = ProviderType.OpenAICompatible, BaseUrl = "https://provider.test/v1", Capabilities = ProviderCapabilities.ChatCompletions, CreatedAt = DateTimeOffset.UtcNow };
        var model = new ModelDeployment { Name = name, UpstreamModel = name, ProviderAccountId = provider.Id, Prices = [.. prices] };
        provider.Deployments.Add(model);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.ProviderAccounts.Add(provider);
        await db.SaveChangesAsync(Ct);
        return model;
    }

    private static UsageRecord Record(ModelDeployment model, DateTimeOffset at) => new()
    {
        RequestId = "req_" + Guid.NewGuid().ToString("N"), Timestamp = at, RequestedModel = model.Name, ProviderAccountId = model.ProviderAccountId,
        ProviderName = model.Name, ModelDeploymentId = model.Id, Endpoint = GatewayEndpoint.ChatCompletions, InputTokens = 1_000_000, OutputTokens = 1_000_000, StatusCode = 200,
    };

    private async Task SaveAsync(params UsageRecord[] records)
    {
        using var scope = fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().CopyUsageRecordsAsync(records, Ct);
    }

    private async Task<decimal[]> CostsAsync(params UsageRecord[] records)
    {
        using var scope = fixture.Services.CreateScope();
        var ids = records.Select(r => r.RequestId).ToArray();
        var costs = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.AsNoTracking()
            .Where(u => ids.Contains(u.RequestId)).ToDictionaryAsync(u => u.RequestId, u => u.CostUsd, Ct);
        return [.. ids.Select(id => costs[id])];
    }

    private static async Task<JsonNode?> PreviewAsync(HttpClient client, ModelDeployment model)
    {
        using var response = await client.GetAsync("/api/usage/missing-costs?" + Period, Ct);
        return (await AdminFixture.ReadAsync(response))["models"]!.AsArray().SingleOrDefault(m => m!["modelId"]!.GetValue<Guid>() == model.Id);
    }

    private static async Task<JsonNode> FillAsync(HttpClient client, ModelDeployment model)
    {
        using var response = await client.PostAsJsonAsync("/api/usage/missing-costs",
            new { from = "2026-11-01T00:00:00Z", to = "2026-12-01T00:00:00Z", modelIds = new[] { model.Id } }, Ct);
        return await AdminFixture.ReadAsync(response);
    }
}

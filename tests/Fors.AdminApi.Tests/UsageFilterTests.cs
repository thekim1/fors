using System.Globalization;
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

/// <summary>The filters of the Usage page: the summary and the export answer to the same ones as the request list.</summary>
public sealed class UsageFilterTests(AdminFixture fixture)
{
    // A recent day: RetentionTests, which may run first, moves the shared database's oldest kept record to 90 days ago, and
    // reports read only monthly totals before it. Every request below is limited to the test's own department, team or key.
    private static readonly DateTimeOffset Day = new(DateTime.UtcNow.Date.AddDays(-10).AddHours(10), TimeSpan.Zero);
    private static readonly string Period = $"from={Day.AddHours(-10):yyyy-MM-dd}T00:00:00Z&to={Day.AddHours(14):yyyy-MM-dd}T00:00:00Z";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Summary_export_and_request_list_agree_on_every_filter()
    {
        using var admin = await fixture.ClientAsync();
        var org = await fixture.OrganisationAsync(admin);
        var other = await fixture.OrganisationAsync(admin);
        var (first, second, foreign) = (await KeyAsync(admin, org.Team, "First"), await KeyAsync(admin, org.Team, "Second"), await KeyAsync(admin, other.Team, "Foreign"));
        await SaveAsync(
            Record(org, first, "chat", "eu", 1m), Record(org, first, "chat", "onprem", 2m), Record(org, first, "embed", "eu", 4m), Record(org, first, "chat", null, 0m),
            Record(org, second, "chat", "eu", 8m), Record(other, foreign, "chat", "eu", 16m));

        (string Filter, int Requests, decimal Cost)[] cases =
        [
            ($"departmentId={org.Department}", 5, 15m), ($"teamId={org.Team}", 5, 15m), ($"keyId={first}", 4, 7m), ($"keyId={second}", 1, 8m),
            ($"teamId={org.Team}&model=chat", 4, 11m), ($"teamId={org.Team}&provider=eu", 3, 13m), ($"teamId={org.Team}&provider=-", 1, 0m),
            ($"keyId={first}&model=chat&provider=eu", 1, 1m), ($"keyId={first}&departmentId={other.Department}", 0, 0m), ($"teamId={org.Team}&model=none", 0, 0m),
        ];
        foreach (var (filter, requests, cost) in cases)
        {
            foreach (var group in new[] { "department", "team", "key", "model", "provider", "day" })
            {
                var summary = await GetAsync(admin, $"/api/usage/summary?groupBy={group}&{Period}&{filter}");
                (summary["totalRequests"]!.GetValue<long>(), summary["totalCostUsd"]!.GetValue<decimal>()).ShouldBe((requests, cost), $"{group}: {filter}");
            }

            (await GetAsync(admin, $"/api/usage/requests?{Period}&{filter}"))["total"]!.GetValue<int>().ShouldBe(requests, filter);
            var rows = await ExportAsync(admin, filter);
            (rows.Sum(r => r.Requests), rows.Sum(r => r.Cost)).ShouldBe((requests, cost), filter);
        }
    }

    [Fact]
    public async Task Days_are_those_of_Stockholm_oldest_first_and_other_groups_come_by_cost()
    {
        using var admin = await fixture.ClientAsync();
        var org = await fixture.OrganisationAsync(admin);
        var (cheap, dear) = (await KeyAsync(admin, org.Team, "Cheap"), await KeyAsync(admin, org.Team, "Dear"));
        UsageRecord At(DateTimeOffset time, Guid key, decimal cost)
        {
            var record = Record(org, key, "chat", "eu", cost);
            record.Timestamp = time;
            return record;
        }

        var lateInUtc = Day.AddHours(13).AddMinutes(30); // 23:30 UTC is the next day in Stockholm, all year round
        await SaveAsync(At(lateInUtc, dear, 5m), At(Day, cheap, 1m));

        var days = (await GetAsync(admin, $"/api/usage/summary?groupBy=day&{Period}&teamId={org.Team}"))["rows"]!.AsArray();
        days.Select(r => (r!["key"]!.GetValue<string>(), r["label"]!.GetValue<string>(), r["costUsd"]!.GetValue<decimal>())).ShouldBe(
            [($"{Day:yyyy-MM-dd}", $"{Day:yyyy-MM-dd}", 1m), ($"{Day.AddDays(1):yyyy-MM-dd}", $"{Day.AddDays(1):yyyy-MM-dd}", 5m)]);
        var keys = (await GetAsync(admin, $"/api/usage/summary?groupBy=key&{Period}&teamId={org.Team}"))["rows"]!.AsArray();
        keys.Select(r => r!["label"]!.GetValue<string>()).ShouldBe(["Dear", "Cheap"]);
    }

    [Fact]
    public async Task A_department_admin_sees_nothing_of_another_department_whatever_is_asked_for()
    {
        using var admin = await fixture.ClientAsync();
        var own = await fixture.OrganisationAsync(admin);
        var other = await fixture.OrganisationAsync(admin);
        var (mine, theirs) = (await KeyAsync(admin, own.Team, "Mine"), await KeyAsync(admin, other.Team, "Theirs"));
        await SaveAsync(Record(own, mine, "chat", "eu", 1m), Record(other, theirs, "chat", "eu", 2m));

        using var scoped = await fixture.ClientAsync("department-admin", own.Code);
        foreach (var filter in new[] { $"keyId={theirs}", $"teamId={other.Team}", $"departmentId={other.Department}" })
        {
            (await GetAsync(scoped, $"/api/usage/summary?groupBy=key&{Period}&{filter}"))["totalRequests"]!.GetValue<long>().ShouldBe(0, filter);
            (await ExportAsync(scoped, filter)).ShouldBeEmpty(filter);
        }

        (await GetAsync(scoped, $"/api/usage/summary?groupBy=key&{Period}&model=chat&provider=eu"))["totalCostUsd"]!.GetValue<decimal>().ShouldBe(1m);
        (await ExportAsync(scoped, "model=chat&provider=eu")).ShouldHaveSingleItem().Cost.ShouldBe(1m);
    }

    [Fact]
    public async Task The_audit_log_says_what_an_export_was_limited_to()
    {
        using var admin = await fixture.ClientAsync();
        var model = "audited-" + Guid.NewGuid().ToString("N");
        await ExportAsync(admin, $"model={model}");
        using var scope = fixture.Services.CreateScope();
        var entries = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AuditLog
            .Where(a => a.EntityType == AuditEntities.Usage && a.Action == AuditActions.Export).Select(a => a.Details).ToListAsync(Ct);
        entries.ShouldContain(d => d != null && d.Contains(model));
    }

    private static async Task<Guid> KeyAsync(HttpClient client, Guid team, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/keys", new
        {
            teamId = team, name, allowedModels = Array.Empty<string>(), allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
        }, Ct);
        return (await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["key"]!["id"]!.GetValue<Guid>();
    }

    private static async Task<JsonNode> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private static async Task<List<(long Requests, decimal Cost)>> ExportAsync(HttpClient client, string filter)
    {
        using var response = await client.GetAsync($"/api/usage/export.csv?{Period}&{filter}", Ct);
        response.EnsureSuccessStatusCode();
        return [.. (await response.Content.ReadAsStringAsync(Ct)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split(';'))
            .Select(c => (long.Parse(c[4], CultureInfo.InvariantCulture), decimal.Parse(c[6], CultureInfo.GetCultureInfo("sv-SE"))))];
    }

    private async Task SaveAsync(params UsageRecord[] records)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.UsageRecords.AddRange(records);
        await db.SaveChangesAsync(Ct);
    }

    private static UsageRecord Record((Guid Department, Guid Team, string Code) org, Guid key, string model, string? provider, decimal cost) => new()
    {
        RequestId = "req_" + Guid.NewGuid().ToString("N"), Timestamp = Day, VirtualKeyId = key, TeamId = org.Team, DepartmentId = org.Department,
        Endpoint = GatewayEndpoint.ChatCompletions, RequestedModel = model, ProviderName = provider, InputTokens = 10, OutputTokens = 5, CostUsd = cost,
        Outcome = provider is null ? RequestOutcome.RateLimited : RequestOutcome.Success, StatusCode = provider is null ? 429 : 200,
    };
}

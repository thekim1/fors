using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>The audit log names what an entry is about (<c>entityName</c>), so nobody has to look an id up.</summary>
public sealed class AuditNamesTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonObject[]> EntriesAsync(HttpClient client, string type, Guid id)
    {
        using var response = await client.GetAsync($"/api/audit?entityType={type}&pageSize=200", Ct);
        return [.. (await AdminFixture.ReadAsync(response))["items"]!.AsArray().Select(e => e!.AsObject()).Where(e => e["entityId"]?.GetValue<string>() == id.ToString())];
    }

    [Fact]
    public async Task An_entry_keeps_the_name_it_was_recorded_with_after_a_rename_and_a_delete()
    {
        using var client = await fixture.ClientAsync();
        var org = await fixture.OrganisationAsync(client);
        using var created = await client.PostAsJsonAsync("/api/teams", new { departmentId = org.Department, name = "Old name" }, Ct);
        var team = (await AdminFixture.ReadAsync(created, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        using var renamed = await client.PutAsJsonAsync($"/api/teams/{team}", new { departmentId = org.Department, name = "New name", isActive = true }, Ct);
        renamed.EnsureSuccessStatusCode();
        using var deleted = await client.DeleteAsync($"/api/teams/{team}", Ct);
        deleted.EnsureSuccessStatusCode();

        (await EntriesAsync(client, "Team", team)).Select(e => (e["action"]!.GetValue<string>(), e["entityName"]!.GetValue<string>()))
            .ShouldBe([("delete", "New name"), ("update", "New name"), ("create", "Old name")]);
    }

    [Fact]
    public async Task An_entry_without_a_name_gets_todays_and_a_budget_its_owners()
    {
        using var client = await fixture.ClientAsync();
        var org = await fixture.OrganisationAsync(client);
        using var budget = await client.PostAsJsonAsync("/api/budgets",
            new { scope = "Department", scopeId = org.Department, limitUsd = 100, period = "Monthly", alertThresholds = new[] { 80 }, isActive = true }, Ct);
        var budgetId = (await AdminFixture.ReadAsync(budget, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var gone = Guid.NewGuid();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            AuditLogEntry Entry(Guid id, string? details) =>
                new() { Actor = "test", Action = "price", EntityType = "Department", EntityId = id.ToString(), Details = details, Timestamp = DateTimeOffset.UtcNow };
            db.AuditLog.AddRange(Entry(org.Department, """{"before":null,"after":{"inputPerMillionUsd":1}}"""), Entry(org.Department, "not JSON"), Entry(gone, "{broken"));
            await db.SaveChangesAsync(Ct);
        }

        (await EntriesAsync(client, "Budget", budgetId)).ShouldHaveSingleItem()["entityName"]!.GetValue<string>().ShouldBe("Department " + org.Code);
        (await EntriesAsync(client, "Department", org.Department)).Select(e => e["entityName"]!.GetValue<string>()).Distinct().ShouldBe(["Department " + org.Code]);
        (await EntriesAsync(client, "Department", gone)).ShouldHaveSingleItem()["entityName"].ShouldBeNull();
    }
}

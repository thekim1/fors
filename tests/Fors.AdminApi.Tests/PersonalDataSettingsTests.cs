using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Infrastructure.Auditing;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Tests;

public sealed class PersonalDataSettingsTests(AdminFixture fixture)
{
    private const string Url = "/api/settings/personal-data";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Filter(string name = "Diarienummer", string pattern = @"\bKS-\d{4}/\d{5}\b", string placeholder = "DIARIENUMMER", string mode = "Detect") =>
        new { name, pattern, placeholder, mode };

    [Theory]
    [InlineData(null, 401)]
    [InlineData("viewer", 403)]
    [InlineData("department-admin", 403)]
    public async Task Only_gateway_admins_see_or_change_filters(string? role, int status)
    {
        using var client = await fixture.ClientAsync(role);
        using var read = await client.GetAsync(Url, Ct);
        ((int)read.StatusCode).ShouldBe(status);
        using var write = await client.PutAsJsonAsync(Url, new { filters = Array.Empty<object>(), exceptions = Array.Empty<string>() }, Ct);
        ((int)write.StatusCode).ShouldBe(status);
        using var test = await client.PostAsJsonAsync(Url + "/test", new { text = "x", filters = Array.Empty<object>(), exceptions = Array.Empty<string>() }, Ct);
        ((int)test.StatusCode).ShouldBe(status);
    }

    [Fact]
    public async Task Filters_and_exceptions_round_trip_audited_and_published()
    {
        using var client = await fixture.ClientAsync();
        var changes = new List<InvalidationKind>();
        using var subscription = fixture.Services.GetRequiredService<IInvalidationBus>().Subscribe(changes.Add);

        using var save = await client.PutAsJsonAsync(Url, new
        {
            filters = new[] { Filter(name: " Diarienummer "), Filter("Projekt", "projekt falk", "PROJEKT", "RecordOnly") },
            exceptions = new[] { " info@umea.se ", "INFO@umea.se", "090-16 10 00" },
        }, Ct);
        await AdminFixture.ReadAsync(save);
        changes.ShouldContain(InvalidationKind.Config);

        using var read = await client.GetAsync(Url, Ct);
        var saved = await AdminFixture.ReadAsync(read);
        saved["builtIn"]!.AsArray().Count.ShouldBe(5);
        saved["filters"]!.AsArray().Select(f => $"{f!["name"]}|{f["pattern"]}|{f["placeholder"]}|{f["mode"]}")
            .ShouldBe([@"Diarienummer|\bKS-\d{4}/\d{5}\b|DIARIENUMMER|Detect", "Projekt|projekt falk|PROJEKT|RecordOnly"]);
        saved["exceptions"]!.AsArray().Select(e => e!.GetValue<string>()).ShouldBe(["info@umea.se", "090-16 10 00"]);

        using (var scope = fixture.Services.CreateScope())
        {
            var audits = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AuditLog
                .Where(a => a.EntityType == AuditEntities.Settings).OrderByDescending(a => a.Id).Take(50).ToListAsync(Ct);
            audits.ShouldContain(a => a.Details != null && a.Details.Contains("projekt falk", StringComparison.Ordinal));
        }

        using var clear = await client.PutAsJsonAsync(Url, new { filters = Array.Empty<object>(), exceptions = Array.Empty<string>() }, Ct);
        (await AdminFixture.ReadAsync(clear))["filters"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_mistake_is_reported_at_its_field()
    {
        using var client = await fixture.ClientAsync();
        using var response = await client.PutAsJsonAsync(Url, new
        {
            filters = new[] { Filter(), Filter(), Filter("Personnummer", "x"), Filter("Trasig", "("), Filter("Fel", "x", "[X]") },
            exceptions = new[] { "19900101-1234" },
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["errors"]!.AsObject().Select(e => e.Key.ToUpperInvariant()).ToList();
        errors.ShouldBe(["FILTERS[1].NAME", "FILTERS[2].NAME", "FILTERS[3].PATTERN", "FILTERS[4].PLACEHOLDER", "EXCEPTIONS"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_slow_filter_is_refused()
    {
        using var client = await fixture.ClientAsync();
        using var response = await client.PutAsJsonAsync(Url, new { filters = new[] { Filter(), Filter("Lucka", @"[a-z].{0,190}\d{9}") }, exceptions = Array.Empty<string>() }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("too slow");
    }

    [Fact]
    public async Task A_draft_can_be_tried_without_saving()
    {
        using var client = await fixture.ClientAsync();
        using var response = await client.PostAsJsonAsync(Url + "/test", new
        {
            text = "KS-2024/00123 för 900101-1234, projekt falk, info@umea.se",
            filters = new[] { Filter(), Filter("Projekt", "projekt falk", "PROJEKT", "RecordOnly") },
            exceptions = new[] { "info@umea.se" },
        }, Ct);
        var result = await AdminFixture.ReadAsync(response);
        result["redacted"]!.GetValue<string>().ShouldBe("[DIARIENUMMER] för [PERSONNUMMER], projekt falk, info@umea.se");
        result["matches"]!.AsArray().Select(m => $"{m!["category"]}={m["value"]}:{m["recordOnly"]}")
            .ShouldBe(["Diarienummer=KS-2024/00123:false", "Personnummer=900101-1234:false", "Projekt=projekt falk:true"]);
    }
}

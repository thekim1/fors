using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Gdm;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>
/// Retirement dates (docs/model-availability.md, <i>Retirement dates</i>). Every date is fixed and nothing compares it with
/// today, because the server never does: it stores dates and lets the console word them.
/// </summary>
public sealed class ModelRetirementTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Unique() => Guid.NewGuid().ToString("N")[..12];

    private static DateOnly? Date(string? text) => text is null ? null : DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    // ---- reading a provider's list ---------------------------------------------------------------------------

    [Theory]
    [InlineData("""{"id":"m","retires_at":"2031-05-20T00:00:00Z"}""", "2031-05-20")] // Anthropic
    [InlineData("""{"id":"m","retires_at":"2031-05-20T23:30:00-07:00"}""", "2031-05-21")] // the day in UTC
    [InlineData("""{"id":"m","shutdown_date":"2031-05-20"}""", "2031-05-20")] // OpenAI
    [InlineData("""{"id":"m","retires_at":null}""", null)]
    [InlineData("""{"id":"m","shutdown_date":"soon"}""", null)]
    [InlineData("""{"id":"m","shutdown_date":1937001600}""", null)]
    [InlineData("""{"id":"m"}""", null)]
    public void The_date_is_read_from_the_fields_providers_publish(string item, string? expected) =>
        ModelListing.RetiresOn((JsonObject)JsonNode.Parse(item)!).ShouldBe(Date(expected));

    [Theory]
    [InlineData("claude-a", "2031-01-01")] // its own entry wins over a snapshot
    [InlineData("claude-b", "2032-02-02")] // the newest snapshot, whatever the order of the list
    [InlineData("claude-b-20250101", "2030-03-03")]
    [InlineData("claude-c", null)] // listed without a date, though a snapshot has one
    public void An_alias_has_the_date_of_its_own_entry_or_of_its_newest_snapshot(string upstream, string? expected)
    {
        var listing = new ModelListing((JsonArray)JsonNode.Parse("""
            [{"id":"claude-a-20250101","retires_at":"2030-01-01T00:00:00Z"},{"id":"claude-a","retires_at":"2031-01-01T00:00:00Z"},
             {"id":"claude-b-20260101","retires_at":"2032-02-02T00:00:00Z"},{"id":"claude-b-20250101","retires_at":"2030-03-03T00:00:00Z"},
             {"id":"claude-c"},{"id":"claude-c-20250101","retires_at":"2030-01-01T00:00:00Z"}]
            """)!, complete: true);

        listing.TryGetRetiresOn(new ModelDeployment { Name = "m", UpstreamModel = upstream }, out var date).ShouldBeTrue();
        date.ShouldBe(Date(expected));
    }

    [Fact]
    public async Task Gdm_dates_come_from_its_public_catalogue_and_stay_when_it_says_nothing_about_the_model()
    {
        var model = new ModelDeployment { Name = "oss", UpstreamModel = "gpt-oss-120b" };
        var provider = new ProviderAccount { Name = "gdm", BaseUrl = "https://gdm.test", Type = ProviderType.Gdm, Deployments = [model] };
        var listing = new ModelListing((JsonArray)JsonNode.Parse("""[{"id":"gpt-oss-120b"}]""")!, complete: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>(); // nothing is saved

        void Record(GdmCatalog? catalog) => ModelAvailabilityService.Record(db, provider, listing, null, "test", DateTimeOffset.UnixEpoch, catalog);
        static GdmCatalog Catalog(string id, DateTimeOffset? retiresAt) => new([new(id, ["chatcompletion"], null, null, null, retiresAt, new(null, null, null, null, null))]);

        Record(Catalog("gpt-oss-120b", new DateTimeOffset(2031, 5, 20, 0, 0, 0, TimeSpan.Zero)));
        model.RetiresOn.ShouldBe(new DateOnly(2031, 5, 20));

        Record(null);
        Record(GdmCatalog.Empty); // the catalogue could not be read
        Record(Catalog("another", null));
        model.RetiresOn.ShouldBe(new DateOnly(2031, 5, 20));

        Record(Catalog("gpt-oss-120b", null)); // GDM took the date back
        model.RetiresOn.ShouldBeNull();
        db.ChangeTracker.Entries<AuditLogEntry>().Count().ShouldBe(2); // set and cleared; the readings in between changed nothing
    }

    // ---- the admin API ---------------------------------------------------------------------------------------

    private sealed record TestProvider(Guid Id, string Host);

    private static async Task<TestProvider> ProviderAsync(HttpClient client, string type)
    {
        var name = "p-" + Unique();
        var host = name + ".provider.test";
        using var response = await client.PostAsJsonAsync("/api/providers", new
        {
            name, baseUrl = $"https://{host}/v1", type, authMode = type == "Anthropic" ? "XApiKeyHeader" : "Bearer", residency = "Eu",
            timeoutSeconds = 10, isEnabled = true, credential = "secret", disableUnlistedModels = true,
        }, Ct);
        return new TestProvider((await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["id"]!.GetValue<Guid>(), host);
    }

    private static object Body(TestProvider provider, string name, string? retiresOn = null, string? providerRetiresOn = null, string upstream = "model-x") => new
    {
        providerId = provider.Id, name, upstreamModel = upstream, kind = "Chat", parameterProfile = "Standard", isEnabled = true, retiresOn, providerRetiresOn,
    };

    private static async Task<JsonNode> CreateAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync("/api/models", body, Ct);
        return await AdminFixture.ReadAsync(response, HttpStatusCode.Created);
    }

    private static async Task<JsonNode> PutAsync(HttpClient client, Guid id, object body, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await client.PutAsJsonAsync($"/api/models/{id}", body, Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    private static void Lists(TestProvider provider, string entry) =>
        AdminFixture.ProviderLists[provider.Host] = (HttpStatusCode.OK, $$"""{"data":[{{entry}}]}""");

    private static async Task<JsonNode> DiscoverAsync(HttpClient client, TestProvider provider)
    {
        using var response = await client.PostAsync($"/api/providers/{provider.Id}/discover-models", JsonContent.Create(new { }), Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private static async Task<(string? Effective, string? Admin, string? Provider)> DatesAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync("/api/models", Ct);
        return Dates((await AdminFixture.ReadAsync(response)).AsArray().Single(m => m!["id"]!.GetValue<Guid>() == id)!);
    }

    private static (string? Effective, string? Admin, string? Provider) Dates(JsonNode model) =>
        ((string?)model["retiresOn"], (string?)model["retiresOnOverride"], (string?)model["providerRetiresOn"]);

    [Theory]
    [InlineData("Anthropic", "retires_at", "T00:00:00Z")]
    [InlineData("OpenAI", "shutdown_date", "")]
    public async Task A_date_the_provider_moves_or_removes_is_updated_or_cleared_and_an_admins_date_stays(string type, string field, string suffix)
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client, type);
        var follows = (await CreateAsync(client, Body(provider, "follows-" + Unique())))["id"]!.GetValue<Guid>();
        var own = (await CreateAsync(client, Body(provider, "own-" + Unique(), retiresOn: "2031-03-01")))["id"]!.GetValue<Guid>();

        Lists(provider, $$"""{"id":"model-x","{{field}}":"2031-05-20{{suffix}}"}""");
        var discovered = await DiscoverAsync(client, provider);
        ((string?)discovered["models"]!.AsArray().Single()!["retiresOn"]).ShouldBe("2031-05-20");
        (await DatesAsync(client, follows)).ShouldBe(("2031-05-20", null, "2031-05-20"));
        (await DatesAsync(client, own)).ShouldBe(("2031-03-01", "2031-03-01", "2031-05-20"));

        // The nightly check reads the same.
        Lists(provider, $$"""{"id":"model-x","{{field}}":"2031-09-30{{suffix}}"}""");
        await fixture.Services.GetRequiredService<ModelAvailabilityCheck>().RunOnceAsync(Ct);
        (await DatesAsync(client, follows)).ShouldBe(("2031-09-30", null, "2031-09-30"));
        (await DatesAsync(client, own)).ShouldBe(("2031-03-01", "2031-03-01", "2031-09-30"));

        Lists(provider, $$"""{"id":"model-x","{{field}}":null}""");
        await DiscoverAsync(client, provider);
        (await DatesAsync(client, follows)).ShouldBe((null, null, null));
        (await DatesAsync(client, own)).ShouldBe(("2031-03-01", "2031-03-01", null));

        await using var scope = fixture.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AuditLog.AsNoTracking()
            .Where(a => a.EntityId == follows.ToString() && a.Action == "availability").ToListAsync(Ct);
        audit.Count.ShouldBe(3);
        audit.Count(a => a.Actor == ModelAvailabilityService.SystemActor).ShouldBe(1);
    }

    [Fact]
    public async Task A_failed_or_empty_list_and_a_model_that_is_gone_keep_the_last_known_date()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client, "OpenAI");
        var id = (await CreateAsync(client, Body(provider, "m-" + Unique(), providerRetiresOn: "2031-05-20")))["id"]!.GetValue<Guid>();
        (await DatesAsync(client, id)).ShouldBe(("2031-05-20", null, "2031-05-20")); // from discovery, for a new model

        Lists(provider, "");
        await DiscoverAsync(client, provider);
        Lists(provider, """{"id":"another"}""");
        await DiscoverAsync(client, provider);

        (await DatesAsync(client, id)).ShouldBe(("2031-05-20", null, "2031-05-20"));
    }

    [Fact]
    public async Task A_passed_date_disables_nothing()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client, "Anthropic"); // it may disable models that are no longer listed
        var id = (await CreateAsync(client, Body(provider, "m-" + Unique())))["id"]!.GetValue<Guid>();
        var own = (await CreateAsync(client, Body(provider, "own-" + Unique(), retiresOn: "2020-01-01")))["id"]!.GetValue<Guid>();
        Lists(provider, """{"id":"model-x","lifecycle":"deprecated","retires_at":"2020-05-20T00:00:00Z"}""");

        await fixture.Services.GetRequiredService<ModelAvailabilityCheck>().RunOnceAsync(Ct);

        (await DatesAsync(client, id)).Effective.ShouldBe("2020-05-20");
        await using var scope = fixture.Services.CreateAsyncScope();
        var models = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().ModelDeployments.AsNoTracking()
            .Where(m => m.Id == id || m.Id == own).ToListAsync(Ct);
        models.Count.ShouldBe(2);
        models.ShouldAllBe(m => m.IsEnabled && !m.IsUnlisted);
    }

    [Fact]
    public async Task An_admin_sets_and_removes_a_date_and_a_change_that_does_not_name_it_keeps_it()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client, "OpenAI");
        var name = "m-" + Unique();
        var id = (await CreateAsync(client, Body(provider, name, providerRetiresOn: "2031-05-20")))["id"]!.GetValue<Guid>();

        Dates(await PutAsync(client, id, Body(provider, name, retiresOn: "2031-03-01"))).ShouldBe(("2031-03-01", "2031-03-01", "2031-05-20"));
        Dates(await PutAsync(client, id, Body(provider, name))).ShouldBe(("2031-03-01", "2031-03-01", "2031-05-20")); // null is as omitted
        (await PutAsync(client, id, Body(provider, name, retiresOn: "1 March"), HttpStatusCode.BadRequest)).ToJsonString().ShouldContain("YYYY-MM-DD");
        Dates(await PutAsync(client, id, Body(provider, name, retiresOn: ""))).ShouldBe(("2031-05-20", null, "2031-05-20"));

        // The provider's date is about the upstream model.
        Dates(await PutAsync(client, id, Body(provider, name, upstream: "model-y"))).ShouldBe((null, null, null));
    }

    [Fact]
    public async Task The_configuration_document_carries_the_admins_date_only()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client, "OpenAI");
        var (own, follows) = ("own-" + Unique(), "follows-" + Unique());
        await CreateAsync(client, Body(provider, own, retiresOn: "2031-03-01", providerRetiresOn: "2031-05-20"));
        await CreateAsync(client, Body(provider, follows, providerRetiresOn: "2031-05-20"));

        using var response = await client.GetAsync("/api/ops/config/export", Ct);
        var models = (await AdminFixture.ReadAsync(response))["models"]!.AsArray();

        (string?, string?) Exported(string name)
        {
            var configuration = models.Select(m => m!["configuration"]!).Single(m => (string?)m["name"] == name);
            return ((string?)configuration["retiresOn"], (string?)configuration["providerRetiresOn"]);
        }
        Exported(own).ShouldBe(("2031-03-01", null));
        Exported(follows).ShouldBe((null, null));
    }
}

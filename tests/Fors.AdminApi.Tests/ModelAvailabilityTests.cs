using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Catalog.Availability;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>
/// Models a provider no longer lists, as docs/model-availability.md defines them. Providers answer from
/// <see cref="AdminFixture.ProviderLists"/> under a host of the test's own; assertions look only at the test's rows.
/// </summary>
public sealed class ModelAvailabilityTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Unique() => Guid.NewGuid().ToString("N")[..12];

    // ---- which listings count and when a model is listed -------------------------------------------------

    private static ModelListing Listing(string json, bool complete = true) => new((JsonArray)JsonNode.Parse(json)!, complete);

    private static ModelDeployment Model(string upstream) => new() { Name = upstream, UpstreamModel = upstream };

    [Theory]
    [InlineData("gpt-4.1", true)]
    [InlineData("GPT-4.1", true)] // case is ignored
    [InlineData("llama3", true)] // llama3:latest is listed
    [InlineData("qwen3:latest", true)] // qwen3 is listed
    [InlineData("claude-sonnet-4-5", true)] // its dated snapshot claude-sonnet-4-5-20250929 is listed
    [InlineData("gpt-4o", true)] // gpt-4o-2024-08-06 is listed
    [InlineData("gpt-4", false)] // gpt-4.1 is another model
    [InlineData("claude-sonnet", false)] // only a date may follow the alias
    [InlineData("docling", false)]
    public void A_model_is_listed_by_its_upstream_model_an_ollama_tag_or_a_dated_snapshot(string upstream, bool listed)
    {
        var listing = Listing("""
            [{"id":"gpt-4.1"},{"model":"llama3:latest","name":"llama3:latest"},{"name":"qwen3"},
             {"id":"claude-sonnet-4-5-20250929"},{"id":"gpt-4o-2024-08-06"},{"id":"gpt-4o-mini"}]
            """);

        listing.Lists(Model(upstream)).ShouldBe(listed);
    }

    [Fact]
    public void Only_a_complete_list_with_models_is_conclusive()
    {
        Listing("""[{"id":"a"}]""").IsConclusive.ShouldBeTrue();
        Listing("[]").IsConclusive.ShouldBeFalse();
        Listing("[]").InconclusiveReason.ShouldNotBeNull();
        Listing("""[{"id":"a"}]""", complete: false).IsConclusive.ShouldBeFalse();
        Listing("""[{"object":"model"}]""").IsConclusive.ShouldBeFalse(); // entries without an id say nothing
    }

    // ---- helpers -------------------------------------------------------------------------------------------

    private sealed record TestProvider(Guid Id, string Name, string Host);

    private static async Task<TestProvider> ProviderAsync(HttpClient client, string type = "OpenAI", bool disableUnlisted = false)
    {
        var name = "p-" + Unique();
        var host = name + ".provider.test";
        using var response = await client.PostAsJsonAsync("/api/providers", new
        {
            name, baseUrl = $"https://{host}/v1", type, authMode = type == "Anthropic" ? "XApiKeyHeader" : "Bearer", residency = "Eu",
            timeoutSeconds = 10, isEnabled = true, credential = "secret", disableUnlistedModels = disableUnlisted,
        }, Ct);
        var id = (await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        return new TestProvider(id, name, host);
    }

    private static async Task<Guid> ModelAsync(HttpClient client, TestProvider provider, string upstream, string kind = "Chat")
    {
        using var response = await client.PostAsJsonAsync("/api/models", new
        {
            providerId = provider.Id, name = upstream + "-" + Unique(), upstreamModel = upstream, kind, parameterProfile = "Standard", isEnabled = true,
        }, Ct);
        return (await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
    }

    private static void Lists(TestProvider provider, params string[] ids) =>
        AdminFixture.ProviderLists[provider.Host] = (HttpStatusCode.OK, new JsonObject { ["data"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject { ["id"] = id })]) }.ToJsonString());

    private static async Task<JsonNode> DiscoverAsync(HttpClient client, TestProvider provider, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await client.PostAsync($"/api/providers/{provider.Id}/discover-models", JsonContent.Create(new { }), Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    private static async Task<Guid> RouteAsync(HttpClient client, params Guid[] models)
    {
        using var response = await client.PostAsJsonAsync("/api/routes", new
        {
            name = "r-" + Unique(), kind = "Chat", isEnabled = true, targets = models.Select((m, i) => new { modelId = m, priority = i, weight = 1 }).ToArray(),
        }, Ct);
        return (await AdminFixture.ReadAsync(response, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
    }

    private static async Task<JsonNode> UnlistedAsync(HttpClient client, Guid model)
    {
        using var response = await client.GetAsync("/api/models/unlisted", Ct);
        return (await AdminFixture.ReadAsync(response)).AsArray().Single(m => m!["id"]!.GetValue<Guid>() == model)!;
    }

    private static async Task<bool> IsUnlistedAsync(HttpClient client, Guid model)
    {
        using var response = await client.GetAsync("/api/models/unlisted", Ct);
        return (await AdminFixture.ReadAsync(response)).AsArray().Any(m => m!["id"]!.GetValue<Guid>() == model);
    }

    private async Task<T> DbAsync<T>(Func<GatewayDbContext, Task<T>> read)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    // ---- discovery records the listing ---------------------------------------------------------------------

    [Fact]
    public async Task Discover_flags_a_model_the_provider_no_longer_lists_and_unflags_it_when_it_is_back()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client);
        var kept = await ModelAsync(client, provider, "gpt-kept");
        var gone = await ModelAsync(client, provider, "gpt-gone");
        Lists(provider, "gpt-kept", "gpt-new");

        var result = await DiscoverAsync(client, provider);

        result["models"]!.AsArray().Select(m => m!["id"]!.GetValue<string>()).ShouldBe(["gpt-kept", "gpt-new"]);
        var unlisted = result["unlisted"]!.AsArray().Single()!;
        unlisted["id"]!.GetValue<Guid>().ShouldBe(gone);
        unlisted["severity"]!.GetValue<string>().ShouldBe("Notice"); // used nowhere
        var since = unlisted["unlistedSince"]!.GetValue<DateTimeOffset>();

        // A second listing keeps the first date.
        (await DiscoverAsync(client, provider))["unlisted"]!.AsArray().Single()!["unlistedSince"]!.GetValue<DateTimeOffset>().ShouldBe(since);
        (await IsUnlistedAsync(client, kept)).ShouldBeFalse();

        Lists(provider, "gpt-kept", "gpt-gone");
        (await DiscoverAsync(client, provider))["unlisted"]!.AsArray().ShouldBeEmpty();
        var model = await DbAsync(db => db.ModelDeployments.AsNoTracking().SingleAsync(m => m.Id == gone, Ct));
        model.UpstreamMissingSince.ShouldBeNull();
        model.UpstreamLastSeenAt.ShouldNotBeNull();
        model.IsEnabled.ShouldBeTrue();

        var audit = await DbAsync(db => db.AuditLog.AsNoTracking().Where(a => a.EntityId == gone.ToString() && a.Action == "availability").ToListAsync(Ct));
        audit.Count.ShouldBe(2); // gone, then back; the repeated listing wrote nothing
        var providerRow = await DbAsync(db => db.ProviderAccounts.AsNoTracking().SingleAsync(p => p.Id == provider.Id, Ct));
        providerRow.ModelsCheckedAt.ShouldNotBeNull();
        providerRow.ModelsCheckError.ShouldBeNull();
    }

    [Fact]
    public async Task A_failed_empty_or_partial_listing_flags_nothing_and_says_why()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client);
        var model = await ModelAsync(client, provider, "gpt-x");

        AdminFixture.ProviderLists[provider.Host] = (HttpStatusCode.InternalServerError, "{}");
        await DiscoverAsync(client, provider, HttpStatusCode.BadGateway);
        (await DbAsync(db => db.ProviderAccounts.AsNoTracking().SingleAsync(p => p.Id == provider.Id, Ct))).ModelsCheckError.ShouldNotBeNull();

        Lists(provider);
        (await DiscoverAsync(client, provider))["unlisted"]!.AsArray().ShouldBeEmpty();
        (await DbAsync(db => db.ProviderAccounts.AsNoTracking().SingleAsync(p => p.Id == provider.Id, Ct))).ModelsCheckError!.ShouldContain("empty");

        var anthropic = await ProviderAsync(client, "Anthropic");
        var claude = await ModelAsync(client, anthropic, "claude-x");
        AdminFixture.ProviderLists[anthropic.Host] = (HttpStatusCode.OK, """{"data":[{"id":"claude-y"}],"has_more":true}""");
        await DiscoverAsync(client, anthropic);

        (await IsUnlistedAsync(client, model)).ShouldBeFalse();
        (await IsUnlistedAsync(client, claude)).ShouldBeFalse();
        (await DbAsync(db => db.ProviderAccounts.AsNoTracking().SingleAsync(p => p.Id == anthropic.Id, Ct))).ModelsCheckError!.ShouldContain("incomplete");
    }

    // ---- what an unlisted model affects --------------------------------------------------------------------

    [Fact]
    public async Task Severity_follows_whether_its_routes_and_rules_keep_a_working_target()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client);
        var gone = await ModelAsync(client, provider, "gone-a");
        var alone = await ModelAsync(client, provider, "gone-b");
        var other = await ModelAsync(client, provider, "kept");
        var unused = await ModelAsync(client, provider, "gone-c");
        await RouteAsync(client, gone, other);
        var only = await RouteAsync(client, alone);
        Lists(provider, "kept");
        await DiscoverAsync(client, provider);

        var degraded = await UnlistedAsync(client, gone);
        degraded["severity"]!.GetValue<string>().ShouldBe("Warning");
        degraded["routes"]!.AsArray().Single()!["hasWorkingTarget"]!.GetValue<bool>().ShouldBeTrue();

        var broken = await UnlistedAsync(client, alone);
        broken["severity"]!.GetValue<string>().ShouldBe("Critical");
        broken["routes"]!.AsArray().Single()!["id"]!.GetValue<Guid>().ShouldBe(only);
        broken["routes"]!.AsArray().Single()!["hasWorkingTarget"]!.GetValue<bool>().ShouldBeFalse();

        (await UnlistedAsync(client, unused))["severity"]!.GetValue<string>().ShouldBe("Notice");

        // A routing rule naming the model, with no other target, has no working target either.
        var name = (await DbAsync(db => db.ModelDeployments.AsNoTracking().SingleAsync(m => m.Id == unused, Ct))).Name;
        using (var rule = await client.PostAsJsonAsync("/api/routing-rules", new
        {
            name = "rule-" + Unique(), scope = "Global", scopeIds = Array.Empty<Guid>(), condition = $"headers['x-{Unique()}'] == 'a'", priority = 0,
            chain = false, isEnabled = true, targets = new[] { new { model = name, weight = 1 } }, fallbacks = Array.Empty<string>(),
        }, Ct))
        {
            await AdminFixture.ReadAsync(rule, HttpStatusCode.Created);
        }
        var ruled = await UnlistedAsync(client, unused);
        ruled["severity"]!.GetValue<string>().ShouldBe("Critical");
        ruled["routingRules"]!.AsArray().Single()!["hasWorkingTarget"]!.GetValue<bool>().ShouldBeFalse();

        // Acknowledged: kept as it is, without a warning, until the provider lists it again.
        using (var ack = await client.PostAsJsonAsync($"/api/models/{alone}/acknowledge-unlisted", new { acknowledged = true }, Ct))
        {
            var acknowledged = await AdminFixture.ReadAsync(ack);
            acknowledged["acknowledged"]!.GetValue<bool>().ShouldBeTrue();
            acknowledged["severity"]!.GetValue<string>().ShouldBe("Notice");
        }
        using (var listed = await client.PostAsJsonAsync($"/api/models/{other}/acknowledge-unlisted", new { acknowledged = true }, Ct))
        {
            listed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        // Disabling the model the route still has a target for leaves nothing to warn about.
        using (var disable = await client.PostAsJsonAsync($"/api/models/{gone}/enabled", new { enabled = false }, Ct))
        {
            (await AdminFixture.ReadAsync(disable))["isEnabled"]!.GetValue<bool>().ShouldBeFalse();
        }
        (await UnlistedAsync(client, gone))["severity"]!.GetValue<string>().ShouldBe("Notice");
    }

    // ---- replacing ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Replace_moves_routes_and_rules_to_the_new_model_and_disables_the_old_one()
    {
        using var client = await fixture.ClientAsync();
        var provider = await ProviderAsync(client);
        var gone = await ModelAsync(client, provider, "old");
        var next = await ModelAsync(client, provider, "new");
        var both = await RouteAsync(client, gone, next);
        var single = await RouteAsync(client, gone);
        var names = await DbAsync(db => db.ModelDeployments.AsNoTracking().Where(m => m.Id == gone || m.Id == next).ToDictionaryAsync(m => m.Id, m => m.Name, Ct));
        Guid ruleId;
        using (var rule = await client.PostAsJsonAsync("/api/routing-rules", new
        {
            name = "rule-" + Unique(), scope = "Global", scopeIds = Array.Empty<Guid>(), condition = $"headers['x-{Unique()}'] == 'a'", priority = 0,
            chain = false, isEnabled = true, targets = new[] { new { model = names[gone], weight = 1 } }, fallbacks = new[] { names[next], names[gone] },
        }, Ct))
        {
            ruleId = (await AdminFixture.ReadAsync(rule, HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        }
        var embedding = await ModelAsync(client, provider, "embed", "Embedding");
        using (var wrongKind = await client.PostAsJsonAsync($"/api/models/{gone}/replace", new { replacementId = embedding }, Ct))
        {
            wrongKind.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using var response = await client.PostAsJsonAsync($"/api/models/{gone}/replace", new { replacementId = next }, Ct);

        var changed = await AdminFixture.ReadAsync(response);
        changed["routes"]!.AsArray().Count.ShouldBe(2);
        changed["routingRules"]!.AsArray().Count.ShouldBe(1);
        var routes = await DbAsync(db => db.RouteTargets.AsNoTracking().Where(t => t.RouteAliasId == both || t.RouteAliasId == single).ToListAsync(Ct));
        routes.Where(t => t.RouteAliasId == both).Select(t => t.ModelDeploymentId).ShouldBe([next]); // already there: the old one just goes
        routes.Where(t => t.RouteAliasId == single).Select(t => t.ModelDeploymentId).ShouldBe([next]);
        var saved = await DbAsync(db => db.RoutingRules.AsNoTracking().Include(r => r.Targets).SingleAsync(r => r.Id == ruleId, Ct));
        saved.Targets.Single().Model.ShouldBe(names[next]);
        saved.Fallbacks.ShouldBe([names[next]]);
        (await DbAsync(db => db.ModelDeployments.AsNoTracking().SingleAsync(m => m.Id == gone, Ct))).IsEnabled.ShouldBeFalse();
    }

    // ---- the nightly check ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_nightly_check_flags_models_and_disables_only_where_the_provider_allows_and_routes_keep_a_target()
    {
        using var client = await fixture.ClientAsync();
        var auto = await ProviderAsync(client, disableUnlisted: true);
        var spare = await ModelAsync(client, auto, "gone-spare");
        var last = await ModelAsync(client, auto, "gone-last");
        var kept = await ModelAsync(client, auto, "kept");
        await RouteAsync(client, spare, kept);
        await RouteAsync(client, last);
        Lists(auto, "kept");
        var manual = await ProviderAsync(client);
        var manualGone = await ModelAsync(client, manual, "gone");
        Lists(manual, "something-else");

        await fixture.Services.GetRequiredService<ModelAvailabilityCheck>().RunOnceAsync(Ct);

        var models = await DbAsync(db => db.ModelDeployments.AsNoTracking().Where(m => m.Id == spare || m.Id == last || m.Id == kept || m.Id == manualGone)
            .ToDictionaryAsync(m => m.Id, Ct));
        models[spare].UpstreamMissingSince.ShouldNotBeNull();
        models[spare].IsEnabled.ShouldBeFalse(); // its route keeps "kept"
        models[last].UpstreamMissingSince.ShouldNotBeNull();
        models[last].IsEnabled.ShouldBeTrue(); // the last target of its route stays
        models[kept].UpstreamMissingSince.ShouldBeNull();
        models[manualGone].UpstreamMissingSince.ShouldNotBeNull();
        models[manualGone].IsEnabled.ShouldBeTrue(); // the provider did not turn automatic disabling on

        var actors = await DbAsync(db => db.AuditLog.AsNoTracking().Where(a => a.EntityId == spare.ToString() && a.Action != "create").Select(a => a.Actor).ToListAsync(Ct));
        actors.ShouldAllBe(a => a == ModelAvailabilityService.SystemActor);
        actors.Count.ShouldBe(2); // flagged, then disabled

        using var status = await client.GetAsync("/api/settings/model-availability", Ct);
        var body = await AdminFixture.ReadAsync(status);
        body["enabled"]!.GetValue<bool>().ShouldBeFalse(); // off in the tests
        body["providers"]!.AsArray().Single(p => p!["id"]!.GetValue<Guid>() == auto.Id)!["checkedAt"].ShouldNotBeNull();
        using var run = await client.PostAsync("/api/settings/model-availability/run", null, Ct);
        run.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Unlisted_models_are_for_gateway_admins_only()
    {
        using var client = await fixture.ClientAsync("viewer");
        using var response = await client.GetAsync("/api/models/unlisted", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>
/// Rules and keys name models and providers in text (docs/providers-and-models.md, <i>The same model from several
/// providers</i>). No change of a name may leave them pointing at nothing, or at something else than before.
/// The database is shared: assertions look only at the test's rows, and everything a test made is removed after it, because
/// other tests export and import the whole database.
/// </summary>
public sealed class ModelReferenceTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private readonly List<Guid> _providers = [];
    private readonly List<Guid> _routes = [];
    private readonly List<Guid> _rules = [];
    private HttpClient _client = null!;
    private Guid _team;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        _team = (await fixture.OrganisationAsync(_client)).Team;
    }

    public async ValueTask DisposeAsync()
    {
        await DbAsync(async db =>
        {
            await db.RoutingRules.Where(r => _rules.Contains(r.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.RouteAliases.Where(r => _routes.Contains(r.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.ModelDeployments.Where(m => _providers.Contains(m.ProviderAccountId)).ExecuteDeleteAsync(CancellationToken.None);
            return await db.ProviderAccounts.Where(p => _providers.Contains(p.Id)).ExecuteDeleteAsync(CancellationToken.None);
        });
        _client.Dispose();
    }

    // ---- helpers -------------------------------------------------------------------------------------------

    private string Name(string prefix) => $"{prefix}-{_id}";

    private async Task<T> DbAsync<T>(Func<GatewayDbContext, Task<T>> read)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await _client.SendAsync(request, Ct);
        if (expected != HttpStatusCode.NoContent)
        {
            return await AdminFixture.ReadAsync(response, expected);
        }

        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return new JsonObject();
    }

    private static Guid Id(JsonNode node) => node["id"]!.GetValue<Guid>();

    private static object ProviderBody(string name) => new
    {
        name, baseUrl = $"https://{name}.provider.test/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu", timeoutSeconds = 10, isEnabled = true,
    };

    private async Task<Guid> ProviderAsync(string name)
    {
        var id = Id(await SendAsync(HttpMethod.Post, "/api/providers", ProviderBody(name), HttpStatusCode.Created));
        _providers.Add(id);
        return id;
    }

    private static object ModelBody(Guid provider, string name, bool confirm = false) => new
    {
        providerId = provider, name, upstreamModel = "up", kind = "Chat", parameterProfile = "Standard", isEnabled = true, confirmSharedName = confirm,
    };

    private async Task<Guid> ModelAsync(Guid provider, string name, bool confirm = false) =>
        Id(await SendAsync(HttpMethod.Post, "/api/models", ModelBody(provider, name, confirm), HttpStatusCode.Created));

    private async Task<Guid> RouteAsync(string name, params Guid[] models)
    {
        var id = Id(await SendAsync(HttpMethod.Post, "/api/routes", new
        {
            name, kind = "Chat", isEnabled = true, targets = models.Select((m, i) => new { modelId = m, priority = i, weight = 1 }),
        }, HttpStatusCode.Created));
        _routes.Add(id);
        return id;
    }

    private async Task<Guid> RuleAsync((string Model, int Weight)[] targets, params string[] fallbacks)
    {
        var id = Id(await SendAsync(HttpMethod.Post, "/api/routing-rules", new
        {
            name = $"rule-{_id}-{_rules.Count}", scope = "Global", condition = $"headers['x-{_id}'] == '1'", isEnabled = true,
            targets = targets.Select(t => new { model = t.Model, weight = t.Weight }), fallbacks,
        }, HttpStatusCode.Created));
        _rules.Add(id);
        return id;
    }

    private async Task<Guid> KeyAsync(string[] models, string[]? providers = null) => Id((await SendAsync(HttpMethod.Post, "/api/keys", new
    {
        teamId = _team, name = Name("key"), allowedModels = models, allowedProviders = providers ?? [], allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
    }, HttpStatusCode.Created))["key"]!);

    /// <summary>The rule's targets as <c>model*weight</c>, its fallbacks, and the names the admin API says do not exist.</summary>
    private async Task<(string[] Targets, string[] Fallbacks, string[] Missing)> RuleStateAsync(Guid id)
    {
        var rule = await SendAsync(HttpMethod.Get, $"/api/routing-rules/{id}", null, HttpStatusCode.OK);
        return ([.. rule["targets"]!.AsArray().Select(t => $"{t!["model"]}*{t["weight"]}")], [.. Strings(rule["fallbacks"]!)], [.. Strings(rule["missingModels"]!)]);
    }

    private static IEnumerable<string> Strings(JsonNode array) => array.AsArray().Select(v => v!.GetValue<string>());

    private Task<VirtualKey> KeyStateAsync(Guid id) => DbAsync(db => db.VirtualKeys.AsNoTracking().SingleAsync(k => k.Id == id, Ct));

    private Task<int> UpdatesAsync(Guid id) => DbAsync(db => db.AuditLog.CountAsync(a => a.EntityId == id.ToString() && a.Action == "update", Ct));

    // ---- delete and rename a model -------------------------------------------------------------------------

    [Fact]
    public async Task A_model_that_a_rule_names_as_provider_and_model_cannot_be_deleted_or_renamed()
    {
        var provider = await ProviderAsync(Name("p"));
        var model = await ModelAsync(provider, Name("m"));
        var qualified = $"{Name("p")}/{Name("m")}";
        var rule = await RuleAsync([(qualified, 1)]);

        var delete = await SendAsync(HttpMethod.Delete, $"/api/models/{model}", null, HttpStatusCode.Conflict);
        delete["routingRules"]!.AsArray().Select(r => Id(r!)).ShouldBe([rule]);
        await SendAsync(HttpMethod.Put, $"/api/models/{model}", ModelBody(provider, Name("other")), HttpStatusCode.Conflict);
        await SendAsync(HttpMethod.Delete, $"/api/providers/{provider}?deleteModels=true", null, HttpStatusCode.Conflict);
        (await RuleStateAsync(rule)).Missing.ShouldBeEmpty();

        await SendAsync(HttpMethod.Delete, $"/api/routing-rules/{rule}", null, HttpStatusCode.NoContent);
        await SendAsync(HttpMethod.Delete, $"/api/providers/{provider}?deleteModels=true", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_rule_that_means_a_route_does_not_hold_the_model_of_the_same_name()
    {
        var provider = await ProviderAsync(Name("p"));
        var model = await ModelAsync(provider, Name("m"));
        var spare = await ModelAsync(provider, Name("spare"));
        await RouteAsync(Name("m"), spare);
        var rule = await RuleAsync([(Name("m"), 1)]);

        await SendAsync(HttpMethod.Put, $"/api/models/{model}", ModelBody(provider, Name("renamed")), HttpStatusCode.OK);
        await SendAsync(HttpMethod.Delete, $"/api/models/{model}", null, HttpStatusCode.NoContent);

        var state = await RuleStateAsync(rule);
        state.Targets.ShouldBe([Name("m") + "*1"]);
        state.Missing.ShouldBeEmpty();
    }

    // ---- rename a provider ---------------------------------------------------------------------------------

    [Fact]
    public async Task Renaming_a_provider_moves_the_rules_and_keys_that_name_it()
    {
        var provider = await ProviderAsync(Name("before"));
        await ModelAsync(provider, Name("m"));
        await ModelAsync(provider, Name("n"));
        var rule = await RuleAsync([($"{Name("before")}/{Name("m")}", 3)], $"{Name("before")}/{Name("n")}");
        var untouchedRule = await RuleAsync([(Name("m"), 1)]);
        var key = await KeyAsync([$"{Name("before")}/{Name("m")}", "something-else"], [Name("before"), "another-provider"]);
        var untouchedKey = await KeyAsync([Name("m")]);

        await SendAsync(HttpMethod.Put, $"/api/providers/{provider}", ProviderBody(Name("after")), HttpStatusCode.OK);

        var state = await RuleStateAsync(rule);
        state.Targets.ShouldBe([$"{Name("after")}/{Name("m")}*3"]);
        state.Fallbacks.ShouldBe([$"{Name("after")}/{Name("n")}"]);
        state.Missing.ShouldBeEmpty();
        var moved = await KeyStateAsync(key);
        moved.AllowedModels.ShouldBe([$"{Name("after")}/{Name("m")}", "something-else"]);
        moved.AllowedProviders.ShouldBe([Name("after"), "another-provider"]);
        (await UpdatesAsync(rule), await UpdatesAsync(key)).ShouldBe((1, 1));

        (await KeyStateAsync(untouchedKey)).AllowedModels.ShouldBe([Name("m")]);
        (await UpdatesAsync(untouchedRule), await UpdatesAsync(untouchedKey)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task A_provider_cannot_take_a_name_that_makes_its_models_collide_with_a_route()
    {
        var provider = await ProviderAsync(Name("before"));
        var model = await ModelAsync(provider, Name("m"));
        await RouteAsync($"{Name("after")}/{Name("m")}", model);

        await SendAsync(HttpMethod.Put, $"/api/providers/{provider}", ProviderBody(Name("after")), HttpStatusCode.Conflict);

        (await DbAsync(db => db.ProviderAccounts.AsNoTracking().SingleAsync(p => p.Id == provider, Ct))).Name.ShouldBe(Name("before"));
    }

    // ---- two providers with one name -----------------------------------------------------------------------

    [Fact]
    public async Task A_name_another_provider_has_needs_a_confirmation_and_then_rules_and_keys_keep_their_model()
    {
        var first = await ProviderAsync(Name("a"));
        var second = await ProviderAsync(Name("b"));
        await ModelAsync(first, Name("m"));
        var rule = await RuleAsync([(Name("m"), 1)], Name("m"));
        var key = await KeyAsync([Name("m")]);

        var problem = await SendAsync(HttpMethod.Post, "/api/models", ModelBody(second, Name("M")), HttpStatusCode.Conflict);

        problem["code"]!.GetValue<string>().ShouldBe("model_name_shared");
        problem["existing"]!.GetValue<string>().ShouldBe($"{Name("a")}/{Name("m")}");
        problem["added"]!.GetValue<string>().ShouldBe($"{Name("b")}/{Name("M")}");
        Strings(problem["routingRules"]!).ShouldBe([$"rule-{_id}-0"]);
        problem["keys"]!.GetValue<int>().ShouldBe(1);
        (await RuleStateAsync(rule)).Targets.ShouldBe([Name("m") + "*1"]); // nothing changed yet
        (await KeyStateAsync(key)).AllowedModels.ShouldBe([Name("m")]);

        await ModelAsync(second, Name("M"), confirm: true);

        var state = await RuleStateAsync(rule);
        state.Targets.ShouldBe([$"{Name("a")}/{Name("m")}*1"]);
        state.Fallbacks.ShouldBe([$"{Name("a")}/{Name("m")}"]);
        state.Missing.ShouldBeEmpty();
        (await KeyStateAsync(key)).AllowedModels.ShouldBe([$"{Name("a")}/{Name("m")}"]); // not the second provider's
    }

    [Fact]
    public async Task A_third_provider_with_the_name_is_not_asked_about_but_is_not_allowed_to_older_keys()
    {
        var providers = new[] { await ProviderAsync(Name("a")), await ProviderAsync(Name("b")), await ProviderAsync(Name("c")) };
        await ModelAsync(providers[0], Name("m"));
        await ModelAsync(providers[1], Name("m"), confirm: true);
        var key = await KeyAsync([Name("m")]); // the plain name allows both

        await ModelAsync(providers[2], Name("m"));

        (await KeyStateAsync(key)).AllowedModels.ShouldBe([$"{Name("a")}/{Name("m")}", $"{Name("b")}/{Name("m")}"]);
    }

    [Fact]
    public async Task Renaming_a_model_to_a_name_another_provider_has_asks_too()
    {
        var first = await ProviderAsync(Name("a"));
        var second = await ProviderAsync(Name("b"));
        await ModelAsync(first, Name("m"));
        var other = await ModelAsync(second, Name("n"));
        var rule = await RuleAsync([(Name("m"), 1)]);

        var problem = await SendAsync(HttpMethod.Put, $"/api/models/{other}", ModelBody(second, Name("m")), HttpStatusCode.Conflict);
        problem["code"]!.GetValue<string>().ShouldBe("model_name_shared");
        await SendAsync(HttpMethod.Put, $"/api/models/{other}", ModelBody(second, Name("m"), confirm: true), HttpStatusCode.OK);

        (await RuleStateAsync(rule)).Targets.ShouldBe([$"{Name("a")}/{Name("m")}*1"]);
    }

    [Fact]
    public async Task A_route_of_the_name_keeps_it_for_clients_and_rules_so_nothing_is_asked_or_changed()
    {
        var first = await ProviderAsync(Name("a"));
        var second = await ProviderAsync(Name("b"));
        var model = await ModelAsync(first, Name("m"));
        await RouteAsync(Name("m"), model);
        var rule = await RuleAsync([(Name("m"), 1)]);

        await ModelAsync(second, Name("m"));

        var state = await RuleStateAsync(rule);
        state.Targets.ShouldBe([Name("m") + "*1"]);
        state.Missing.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_import_that_would_share_a_name_needs_the_confirmation_too()
    {
        var first = await ProviderAsync(Name("a"));
        await ProviderAsync(Name("b"));
        await ModelAsync(first, Name("m"));
        var rule = await RuleAsync([(Name("m"), 1)]);
        object Document(bool confirm) => new
        {
            providers = Array.Empty<object>(), routes = Array.Empty<object>(),
            models = new[] { new { providerName = Name("b"), configuration = ModelBody(Guid.Empty, Name("m"), confirm), prices = Array.Empty<object>() } },
        };

        var problem = await SendAsync(HttpMethod.Post, "/api/ops/config/import", Document(false), HttpStatusCode.Conflict);
        problem["code"]!.GetValue<string>().ShouldBe("model_name_shared");
        await SendAsync(HttpMethod.Post, "/api/ops/config/import", Document(true), HttpStatusCode.OK);

        (await RuleStateAsync(rule)).Targets.ShouldBe([$"{Name("a")}/{Name("m")}*1"]);
    }

    [Fact]
    public async Task An_export_with_one_name_at_two_providers_can_be_imported()
    {
        var first = await ProviderAsync(Name("a"));
        var second = await ProviderAsync(Name("b"));
        var models = new[] { await ModelAsync(first, Name("m")), await ModelAsync(second, Name("m"), confirm: true) };
        await RouteAsync(Name("r"), models);
        var document = await SendAsync(HttpMethod.Get, "/api/ops/config/export", null, HttpStatusCode.OK);
        JsonArray Mine(string list, Func<JsonNode, string> name) =>
            [.. document[list]!.AsArray().Where(x => name(x!).EndsWith(_id, StringComparison.Ordinal)).Select(x => x!.DeepClone())];
        var own = new JsonObject
        {
            ["providers"] = Mine("providers", p => p["configuration"]!["name"]!.GetValue<string>()),
            ["models"] = Mine("models", m => m["providerName"]!.GetValue<string>()),
            ["routes"] = Mine("routes", r => r["name"]!.GetValue<string>()),
        };
        own["models"]!.AsArray().Count.ShouldBe(2);

        // Into an environment that has none of it: no client there uses the plain name, so nothing is asked.
        await DbAsync(async db =>
        {
            await db.RouteAliases.Where(r => _routes.Contains(r.Id)).ExecuteDeleteAsync(Ct);
            return await db.ModelDeployments.Where(m => models.Contains(m.Id)).ExecuteDeleteAsync(Ct);
        });
        var created = await SendAsync(HttpMethod.Post, "/api/ops/config/import", own, HttpStatusCode.OK);
        created["created"]!.GetValue<int>().ShouldBe(3); // two models and the route

        var targets = await DbAsync(async db =>
        {
            var route = await db.RouteAliases.AsNoTracking().Include(r => r.Targets).SingleAsync(r => r.Name == Name("r"), Ct);
            _routes.Add(route.Id);
            var ids = route.Targets.OrderBy(t => t.Priority).Select(t => t.ModelDeploymentId).ToList();
            var providers = await db.ModelDeployments.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.ProviderAccountId, Ct);
            return ids.ConvertAll(id => providers[id]);
        });
        targets.ShouldBe([first, second]);

        // Again, over what is there now.
        (await SendAsync(HttpMethod.Post, "/api/ops/config/import", own, HttpStatusCode.OK))["created"]!.GetValue<int>().ShouldBe(0);

        // The same model of one provider twice is still a duplicate.
        own["models"]!.AsArray().Add(own["models"]![0]!.DeepClone());
        await SendAsync(HttpMethod.Post, "/api/ops/config/import", own, HttpStatusCode.BadRequest);
    }

    // ---- replace -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Replace_leaves_a_rule_that_means_a_route_with_the_old_models_name()
    {
        var provider = await ProviderAsync(Name("p"));
        var old = await ModelAsync(provider, Name("old"));
        var next = await ModelAsync(provider, Name("new"));
        var spare = await ModelAsync(provider, Name("spare"));
        var route = await RouteAsync(Name("old"), old, spare);
        var rule = await RuleAsync([(Name("old"), 1)]);

        var result = await SendAsync(HttpMethod.Post, $"/api/models/{old}/replace", new { replacementId = next }, HttpStatusCode.OK);

        result["routes"]!.AsArray().Select(r => r!["name"]!.GetValue<string>()).ShouldBe([Name("old")]);
        result["routingRules"]!.AsArray().ShouldBeEmpty();
        (await RuleStateAsync(rule)).Targets.ShouldBe([Name("old") + "*1"]); // still the route, with its fallback
        (await DbAsync(db => db.RouteTargets.AsNoTracking().Where(t => t.RouteAliasId == route).OrderBy(t => t.Priority).Select(t => t.ModelDeploymentId).ToListAsync(Ct)))
            .ShouldBe([next, spare]);
    }

    [Fact]
    public async Task Replace_joins_targets_that_become_the_same_model_and_adds_their_weights()
    {
        var provider = await ProviderAsync(Name("p"));
        var old = await ModelAsync(provider, Name("old"));
        var next = await ModelAsync(provider, Name("new"));
        await ModelAsync(provider, Name("third"));
        // The new model is already there, under its other name.
        var rule = await RuleAsync([($"{Name("p")}/{Name("old")}", 60), ($"{Name("p")}/{Name("new")}", 30), (Name("third"), 10)], Name("old"), Name("new"));

        await SendAsync(HttpMethod.Post, $"/api/models/{old}/replace", new { replacementId = next }, HttpStatusCode.OK);

        var state = await RuleStateAsync(rule);
        state.Targets.ShouldBe([Name("new") + "*90", Name("third") + "*10"]);
        state.Fallbacks.ShouldBe([Name("new")]);
    }
}

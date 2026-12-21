using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>
/// What an admin is told before a model or provider is changed, and by a refusal (docs/providers-and-models.md, <i>Before a
/// change</i>). The database is shared: each test makes its own rows and looks only at them.
/// </summary>
public sealed class ImpactTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private HttpClient _client = null!;
    private Guid _team;
    private Guid _provider;
    private int _rules;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        _team = (await fixture.OrganisationAsync(_client)).Team;
        _provider = Id(await SendAsync(HttpMethod.Post, "/api/providers", Provider(Name("p")), HttpStatusCode.Created));
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    // ---- helpers -------------------------------------------------------------------------------------------

    private string Name(string prefix) => $"{prefix}-{_id}";

    private static Guid Id(JsonNode node) => node["id"]!.GetValue<Guid>();

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await _client.SendAsync(request, Ct);
        return await AdminFixture.ReadAsync(response, expected);
    }

    private static object Provider(string name) => new
    {
        name, baseUrl = "https://provider.test/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu", timeoutSeconds = 10, isEnabled = true,
    };

    private object Model(string name, bool enabled = true, string kind = "Chat") => new
    {
        providerId = _provider, name, upstreamModel = "up", kind, parameterProfile = "Standard", isEnabled = enabled,
    };

    private async Task<Guid> ModelAsync(string name, bool enabled = true) => Id(await SendAsync(HttpMethod.Post, "/api/models", Model(name, enabled), HttpStatusCode.Created));

    private async Task<Guid> RouteAsync(string name, params Guid[] models) => Id(await SendAsync(HttpMethod.Post, "/api/routes", new
    {
        name, kind = "Chat", isEnabled = true, targets = models.Select((m, i) => new { modelId = m, priority = i, weight = 1 }),
    }, HttpStatusCode.Created));

    private async Task<Guid> RuleAsync(string name, string target, params string[] fallbacks) => Id(await SendAsync(HttpMethod.Post, "/api/routing-rules", new
    {
        name, scope = "Global", condition = $"headers['x-{_id}-{_rules++}'] == '1'", isEnabled = true, targets = new[] { new { model = target, weight = 1 } }, fallbacks,
    }, HttpStatusCode.Created));

    private async Task<Guid> KeyAsync(string name, string[] models, string[]? providers = null) => Id((await SendAsync(HttpMethod.Post, "/api/keys", new
    {
        teamId = _team, name, allowedModels = models, allowedProviders = providers ?? [], allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
    }, HttpStatusCode.Created))["key"]!);

    private static string[] Names(JsonNode uses, Func<JsonNode, bool>? where = null) =>
        [.. uses.AsArray().Where(u => where?.Invoke(u!) != false).Select(u => u!["name"]!.GetValue<string>())];

    private static bool Is(JsonNode use, string property) => use[property]!.GetValue<bool>();

    // ---- impact --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Impact_says_which_routes_and_rules_stop_and_which_keep_a_target()
    {
        var model = await ModelAsync(Name("m"));
        var spare = await ModelAsync(Name("spare"));
        await RouteAsync(Name("only"), model);
        await RouteAsync(Name("both"), model, spare);
        await RouteAsync(Name("other"), spare);
        await RuleAsync(Name("direct"), Name("m"));
        await RuleAsync(Name("covered"), $"{Name("p")}/{Name("m")}", Name("spare"));
        await RuleAsync(Name("through"), Name("only"));   // names the route, not the model
        await RuleAsync(Name("untouched"), Name("both"));

        var impact = await SendAsync(HttpMethod.Get, $"/api/models/{model}/impact", null);

        Names(impact["routes"]!).ShouldBe([Name("only"), Name("both")]);
        Names(impact["routes"]!, u => Is(u, "stops")).ShouldBe([Name("only")]);
        Names(impact["routingRules"]!).ShouldBe([Name("direct"), Name("through"), Name("covered")]);
        Names(impact["routingRules"]!, u => Is(u, "stops")).ShouldBe([Name("direct"), Name("through")]);
        Names(impact["routingRules"]!, u => Is(u, "direct")).ShouldBe([Name("direct"), Name("covered")]);
    }

    [Fact]
    public async Task What_does_not_work_already_is_not_said_to_stop()
    {
        var model = await ModelAsync(Name("off"), enabled: false);
        await RouteAsync(Name("dead"), model);

        var impact = await SendAsync(HttpMethod.Get, $"/api/models/{model}/impact", null);

        var use = impact["routes"]!.AsArray().Single()!;
        (Is(use, "works"), Is(use, "stops")).ShouldBe((false, false));
    }

    [Fact]
    public async Task Impact_names_the_keys_and_those_left_without_a_model_first_and_counts_seven_days_of_requests()
    {
        var model = await ModelAsync(Name("m"));
        await ModelAsync(Name("spare"));
        await KeyAsync(Name("a-both"), [Name("m"), Name("spare")]);
        await KeyAsync(Name("b-only"), [$"{Name("p")}/{Name("m")}", "gone-model"]);
        await KeyAsync(Name("c-other"), [Name("spare")]);
        var revoked = await KeyAsync(Name("d-revoked"), [Name("m")]);
        await DbAsync(async db =>
        {
            await db.VirtualKeys.Where(k => k.Id == revoked).ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, DateTimeOffset.UtcNow), Ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var at in new[] { now.AddDays(-1), now.AddDays(-6), now.AddDays(-8) })
            {
                db.UsageRecords.Add(new UsageRecord { ModelDeploymentId = model, Timestamp = at, RequestId = Guid.NewGuid().ToString("N"), RequestedModel = Name("m") });
            }
            await db.SaveChangesAsync(Ct);
        });

        var impact = await SendAsync(HttpMethod.Get, $"/api/models/{model}/impact", null);

        Names(impact["keys"]!).ShouldBe([Name("b-only"), Name("a-both")]);
        Names(impact["keys"]!, k => Is(k, "onlyThese")).ShouldBe([Name("b-only")]);
        impact["keyCount"]!.GetValue<int>().ShouldBe(2);
        impact["requests7d"]!.GetValue<long>().ShouldBe(2);
    }

    [Fact]
    public async Task A_providers_impact_covers_all_its_models_and_the_keys_limited_to_it()
    {
        var first = await ModelAsync(Name("m"));
        var second = await ModelAsync(Name("n"));
        await RouteAsync(Name("route"), first, second); // each alone would leave the other
        await KeyAsync(Name("limited"), [], [Name("p")]);
        await KeyAsync(Name("two"), [], [Name("p"), "another-provider"]);

        var impact = await SendAsync(HttpMethod.Get, $"/api/providers/{_provider}/impact", null);

        Names(impact["routes"]!, u => Is(u, "stops")).ShouldBe([Name("route")]);
        Names(impact["keys"]!).ShouldBe([Name("limited"), Name("two")]);
        Names(impact["keys"]!, k => Is(k, "onlyThese")).ShouldBe([Name("limited")]);
    }

    [Fact]
    public async Task Impact_of_an_unknown_model_or_provider_is_not_found()
    {
        await SendAsync(HttpMethod.Get, $"/api/models/{Guid.NewGuid()}/impact", null, HttpStatusCode.NotFound);
        await SendAsync(HttpMethod.Get, $"/api/providers/{Guid.NewGuid()}/impact", null, HttpStatusCode.NotFound);
    }

    // ---- refusals ------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_refusal_names_every_route_and_rule_in_the_way()
    {
        var model = await ModelAsync(Name("m"));
        var routes = new[] { await RouteAsync(Name("r1"), model), await RouteAsync(Name("r2"), model) };
        var rules = new[] { await RuleAsync(Name("x1"), Name("m")), await RuleAsync(Name("x2"), $"{Name("p")}/{Name("m")}") };

        void ShouldNameAll(JsonNode problem, bool withRoutes = true)
        {
            problem["code"]!.GetValue<string>().ShouldBe("in_use");
            problem["routes"]!.AsArray().Select(r => Id(r!)).ShouldBe(withRoutes ? routes : []);
            problem["routingRules"]!.AsArray().Select(r => Id(r!)).ShouldBe(rules);
            foreach (var name in new[] { "x1", "x2" }.Concat(withRoutes ? ["r1", "r2"] : []))
            {
                problem["detail"]!.GetValue<string>().ShouldContain(Name(name));
            }
        }

        ShouldNameAll(await SendAsync(HttpMethod.Delete, $"/api/models/{model}", null, HttpStatusCode.Conflict));
        ShouldNameAll(await SendAsync(HttpMethod.Delete, $"/api/providers/{_provider}?deleteModels=true", null, HttpStatusCode.Conflict));
        ShouldNameAll(await SendAsync(HttpMethod.Put, $"/api/models/{model}", Model(Name("renamed")), HttpStatusCode.Conflict), withRoutes: false);

        var kind = await SendAsync(HttpMethod.Put, $"/api/models/{model}", Model(Name("m"), kind: "Embedding"), HttpStatusCode.Conflict);
        kind["routes"]!.AsArray().Select(r => Id(r!)).ShouldBe(routes);
        var rule = await RuleAsync(Name("x3"), Name("r1"));
        var route = await SendAsync(HttpMethod.Delete, $"/api/routes/{routes[0]}", null, HttpStatusCode.Conflict);
        route["routingRules"]!.AsArray().Select(r => Id(r!)).ShouldBe([rule]);
    }

    // ---- lists ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Routes_and_rules_say_why_a_target_does_not_work()
    {
        var model = await ModelAsync(Name("m"));
        await ModelAsync(Name("spare"));
        var route = await RouteAsync(Name("route"), model);
        var rule = await RuleAsync(Name("rule"), Name("m"), Name("route"), Name("spare"));
        (await UnavailableAsync(rule)).ShouldBeEmpty();
        (await TargetProblemAsync(route)).ShouldBeNull();

        await SendAsync(HttpMethod.Post, $"/api/models/{model}/enabled", new { enabled = false });

        (await UnavailableAsync(rule)).ShouldBe([$"{Name("m")}: ModelDisabled", $"{Name("route")}: RouteWithoutTarget"]);
        (await TargetProblemAsync(route)).ShouldBe("ModelDisabled");

        await SendAsync(HttpMethod.Post, $"/api/providers/{_provider}/drain", new { drained = true });
        (await UnavailableAsync(rule)).ShouldContain($"{Name("spare")}: ProviderDrained");
    }

    private async Task<string[]> UnavailableAsync(Guid rule) =>
        [.. (await SendAsync(HttpMethod.Get, $"/api/routing-rules/{rule}", null))["unavailableModels"]!.AsArray().Select(m => $"{m!["model"]}: {m["problem"]}")];

    private async Task<string?> TargetProblemAsync(Guid route) =>
        (await SendAsync(HttpMethod.Get, "/api/routes", null)).AsArray().Single(r => Id(r!) == route)!["targets"]![0]!["problem"]?.GetValue<string>();

    private async Task DbAsync(Func<GatewayDbContext, Task> change)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await change(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }
}

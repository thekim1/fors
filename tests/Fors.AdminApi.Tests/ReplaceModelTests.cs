using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>
/// Replacing any model (docs/providers-and-models.md, <i>Replacing a model</i>): the preview, and what happens to keys. What
/// happens to routes and rules is in <see cref="ModelReferenceTests"/> and <see cref="ModelAvailabilityTests"/>.
/// </summary>
public sealed class ReplaceModelTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private HttpClient _client = null!;
    private Guid _team;
    private Guid _old;
    private Guid _new;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        _team = (await fixture.OrganisationAsync(_client)).Team;
        _old = await ModelAsync(await ProviderAsync("p", "Eu"), "old");
        _new = await ModelAsync(await ProviderAsync("q", "External"), "new");
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    // ---- helpers -------------------------------------------------------------------------------------------

    private string Name(string prefix) => $"{prefix}-{_id}";

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await _client.SendAsync(request, Ct);
        return await AdminFixture.ReadAsync(response, expected);
    }

    private async Task<Guid> CreateAsync(string path, object body)
    {
        var created = await SendAsync(HttpMethod.Post, path, body, HttpStatusCode.Created);
        return (created["key"] ?? created)["id"]!.GetValue<Guid>();
    }

    private Task<Guid> ProviderAsync(string name, string residency) => CreateAsync("/api/providers", new
    {
        name = Name(name), baseUrl = "https://provider.test/v1", type = "OpenAI", authMode = "Bearer", residency, timeoutSeconds = 10, isEnabled = true,
    });

    private Task<Guid> ModelAsync(Guid provider, string name) => CreateAsync("/api/models", new
    {
        providerId = provider, name = Name(name), upstreamModel = "up", kind = "Chat", parameterProfile = "Standard", isEnabled = true,
    });

    private Task<Guid> RouteAsync(string name) => CreateAsync("/api/routes", new
    {
        name = Name(name), kind = "Chat", isEnabled = true, targets = new[] { new { modelId = _old, priority = 0, weight = 1 } },
    });

    private Task<Guid> RuleAsync(string name) => CreateAsync("/api/routing-rules", new
    {
        name = Name(name), scope = "Global", condition = $"headers['x-{_id}'] == '1'", isEnabled = true, targets = new[] { new { model = Name("old"), weight = 1 } },
    });

    private Task<Guid> KeyAsync(string name, string[] models, string[]? providers = null, string[]? residencies = null) => CreateAsync("/api/keys", new
    {
        teamId = _team, name = Name(name), allowedModels = models, allowedProviders = providers ?? [], allowedResidencies = residencies ?? [], piiPolicy = "Off",
    });

    private Task<JsonNode> ReplaceAsync(bool updateKeys = false, bool dryRun = false) =>
        SendAsync(HttpMethod.Post, $"/api/models/{_old}/replace", new { replacementId = _new, updateKeys, dryRun });

    /// <summary>This test's keys in the answer: "name: limit", with "+" when the new model is added.</summary>
    private string[] Keys(JsonNode result) => [.. result["keys"]!.AsArray()
        .Select(k => (Name: k!["name"]!.GetValue<string>(), Text: $": {k["limit"]}{(k["updated"]!.GetValue<bool>() ? "+" : "")}"))
        .Where(k => k.Name.EndsWith(_id, StringComparison.Ordinal)).Select(k => k.Name[..^(_id.Length + 1)] + k.Text)];

    private async Task<T> DbAsync<T>(Func<GatewayDbContext, Task<T>> read)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private Task<List<string>> AllowedModelsAsync(Guid key) => DbAsync(db => db.VirtualKeys.AsNoTracking().Where(k => k.Id == key).Select(k => k.AllowedModels).SingleAsync(Ct));

    private Task<int> AuditedAsync(params Guid[] ids) => DbAsync(db => db.AuditLog.AsNoTracking()
        .CountAsync(a => a.Action == "update" && ids.Select(i => i.ToString()).Contains(a.EntityId), Ct));

    // ---- tests ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_dry_run_changes_nothing_and_lists_what_the_replacement_then_does(bool updateKeys)
    {
        var route = await RouteAsync("route");
        var rule = await RuleAsync("rule");
        var key = await KeyAsync("key", [Name("old")]);
        await KeyAsync("resident", [Name("old")], residencies: ["Eu"]);

        var preview = await ReplaceAsync(updateKeys, dryRun: true);

        (await AuditedAsync(_old, route, rule, key)).ShouldBe(0);
        (await DbAsync(db => db.ModelDeployments.AsNoTracking().Where(m => m.Id == _old).Select(m => m.IsEnabled).SingleAsync(Ct))).ShouldBeTrue();
        (await DbAsync(db => db.RouteTargets.AsNoTracking().Where(t => t.RouteAliasId == route).Select(t => t.ModelDeploymentId).SingleAsync(Ct))).ShouldBe(_old);
        (await DbAsync(db => db.RoutingRules.AsNoTracking().Where(r => r.Id == rule).Select(r => r.Targets.Single().Model).SingleAsync(Ct))).ShouldBe(Name("old"));
        (await AllowedModelsAsync(key)).ShouldBe([Name("old")]);
        preview["routes"]!.AsArray().Single()!["id"]!.GetValue<Guid>().ShouldBe(route);
        preview["routingRules"]!.AsArray().Single()!["id"]!.GetValue<Guid>().ShouldBe(rule);

        var result = await ReplaceAsync(updateKeys);

        // Other tests' keys share the database, so the keys are compared for this test's own.
        Keys(result).ShouldBe(Keys(preview));
        result["routes"]!.ToJsonString().ShouldBe(preview["routes"]!.ToJsonString());
        result["routingRules"]!.ToJsonString().ShouldBe(preview["routingRules"]!.ToJsonString());
        (await AuditedAsync(_old, route, rule)).ShouldBe(3);
    }

    [Fact]
    public async Task Without_the_choice_no_key_is_changed()
    {
        var key = await KeyAsync("key", [Name("old")]);

        Keys(await ReplaceAsync()).ShouldBe(["key: Model"]);

        (await AllowedModelsAsync(key)).ShouldBe([Name("old")]);
        (await AuditedAsync(key)).ShouldBe(0);
    }

    [Fact]
    public async Task With_the_choice_a_key_limited_to_the_old_model_also_gets_the_new_one_and_the_change_is_audited()
    {
        var plain = await KeyAsync("plain", [Name("old")]);
        var qualified = await KeyAsync("qualified", [$"{Name("p")}/{Name("old")}"]);

        Keys(await ReplaceAsync(updateKeys: true)).ShouldBe(["plain: Model+", "qualified: Model+"]);

        (await AllowedModelsAsync(plain)).ShouldBe([Name("old"), Name("new")]);
        (await AllowedModelsAsync(qualified)).ShouldBe([$"{Name("p")}/{Name("old")}", Name("new")]);
        (await AuditedAsync(plain)).ShouldBe(1);
        (await AuditedAsync(qualified)).ShouldBe(1);
    }

    [Fact]
    public async Task A_keys_provider_and_residency_limits_are_reported_and_never_widened()
    {
        await RouteAsync("route");
        var byProvider = await KeyAsync("provider", [Name("old")], providers: [Name("p")]);
        var byResidency = await KeyAsync("residency", [Name("old")], residencies: ["Eu"]);
        await KeyAsync("through", [Name("route")], residencies: ["OnPrem", "Eu"]); // reaches the old model through the route

        Keys(await ReplaceAsync(updateKeys: true)).ShouldBe(["provider: Provider", "residency: Residency", "through: Residency"]);

        (await AllowedModelsAsync(byProvider)).ShouldBe([Name("old")]);
        (await AllowedModelsAsync(byResidency)).ShouldBe([Name("old")]);
        (await AuditedAsync(byProvider, byResidency)).ShouldBe(0);
    }

    [Fact]
    public async Task Keys_that_lose_nothing_are_not_listed()
    {
        await RouteAsync("route");
        await KeyAsync("both", [Name("old"), $"{Name("q")}/{Name("new")}"]);
        await KeyAsync("route-only", [Name("route")]);
        await KeyAsync("other-model", ["another-model"]);
        await KeyAsync("could-not-anyway", [Name("old")], residencies: ["OnPrem"]);
        var revoked = await KeyAsync("revoked", [Name("old")]);
        await DbAsync(db => db.VirtualKeys.Where(k => k.Id == revoked).ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, DateTimeOffset.UtcNow), Ct));

        Keys(await ReplaceAsync(updateKeys: true)).ShouldBeEmpty();
    }
}

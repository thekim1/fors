using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Tests;

/// <summary>
/// <c>GET /api/attention</c> (docs/admin-ui.md, <i>Needs attention</i>): each cause makes one item, and the item is gone when
/// the cause is. The database is shared: each test makes its own rows and looks only at them.
/// </summary>
public sealed class AttentionTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private HttpClient _client = null!;
    private (Guid Department, Guid Team, string Code) _organisation;
    private Guid _provider;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        _organisation = await fixture.OrganisationAsync(_client);
        _provider = Id(await SendAsync(HttpMethod.Post, "/api/providers", new
        {
            name = Name("p"), baseUrl = "https://provider.test/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu", timeoutSeconds = 10, isEnabled = true,
        }, HttpStatusCode.Created));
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
        if (expected == HttpStatusCode.NoContent)
        {
            response.StatusCode.ShouldBe(expected);
            return new JsonObject();
        }
        return await AdminFixture.ReadAsync(response, expected);
    }

    private async Task DbAsync(Func<GatewayDbContext, Task> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private static async Task<List<JsonNode>> AllAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/attention", Ct);
        return [.. (await AdminFixture.ReadAsync(response)).AsArray().Select(i => i!)];
    }

    /// <summary>The items about one thing, as <c>Kind Severity</c>.</summary>
    private async Task<string[]> AboutAsync(Guid id) => [.. (await AllAsync(_client)).Where(i => Id(i) == id).Select(i => $"{i["kind"]} {i["severity"]}")];

    /// <summary>The price is dated well back: one from "now" is not valid yet when the clock steps back (WSL), and the model unpriced.</summary>
    private object Model(string name, bool enabled = true, bool priced = true, string? retiresOn = null) => new
    {
        providerId = _provider, name, upstreamModel = "up", kind = "Chat", parameterProfile = "Standard", isEnabled = enabled, retiresOn,
        price = priced ? new { effectiveFrom = "2026-01-01T00:00:00Z", inputPerMillionUsd = 0m, cachedInputPerMillionUsd = 0m, outputPerMillionUsd = 0m } : null,
    };

    private async Task<Guid> ModelAsync(string name, bool enabled = true, bool priced = true, string? retiresOn = null) =>
        Id(await SendAsync(HttpMethod.Post, "/api/models", Model(name, enabled, priced, retiresOn), HttpStatusCode.Created));

    private Task<JsonNode> SetEnabledAsync(Guid model, bool enabled) => SendAsync(HttpMethod.Post, $"/api/models/{model}/enabled", new { enabled });

    private async Task<Guid> RouteAsync(string name, params Guid[] models) => Id(await SendAsync(HttpMethod.Post, "/api/routes", new
    {
        name, kind = "Chat", isEnabled = true, targets = models.Select((m, i) => new { modelId = m, priority = i, weight = 1 }),
    }, HttpStatusCode.Created));

    private async Task<Guid> RuleAsync(string name, string target, string scope = "Global", params Guid[] owners) => Id(await SendAsync(HttpMethod.Post, "/api/routing-rules", new
    {
        name, scope, scopeIds = owners, condition = $"headers['x-{_id}-{name}'] == '1'", isEnabled = true, targets = new[] { new { model = target, weight = 1 } },
    }, HttpStatusCode.Created));

    private async Task<Guid> KeyAsync(Guid team, int? days) => Id((await SendAsync(HttpMethod.Post, "/api/keys", new
    {
        teamId = team, name = Name("key"), expiresAt = days is { } d ? DateTimeOffset.UtcNow.AddDays(d) : (DateTimeOffset?)null,
        allowedModels = Array.Empty<string>(), allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
    }, HttpStatusCode.Created))["key"]!);

    private static string InDays(int days) => DateTimeOffset.UtcNow.AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    // ---- one item per cause, gone with it --------------------------------------------------------------------

    [Fact]
    public async Task An_open_circuit_is_critical_until_it_closes()
    {
        await SendAsync(HttpMethod.Post, $"/api/ops/providers/{_provider}/circuit", new { state = "Open" }, HttpStatusCode.NoContent);
        (await AboutAsync(_provider)).ShouldBe(["CircuitOpen Critical"]);
        await SendAsync(HttpMethod.Post, $"/api/ops/providers/{_provider}/circuit", new { state = "Closed" }, HttpStatusCode.NoContent);
        (await AboutAsync(_provider)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(CircuitReason.CredentialRejected, ProviderFailureCause.CredentialRejected)]
    [InlineData(CircuitReason.OutOfCredit, ProviderFailureCause.OutOfCredit)]
    public async Task An_unusable_account_is_critical_until_a_new_credential_is_saved(CircuitReason reason, ProviderFailureCause cause)
    {
        var circuits = fixture.Services.GetRequiredService<ICircuitBreakerStore>();
        await circuits.PauseAsync(_provider, reason, TimeSpan.FromMinutes(5), Ct);
        (await AboutAsync(_provider)).ShouldBe([$"{cause} Critical"]);

        // The pause runs out, and the last thing known is still that the account does not work.
        await circuits.SetStateAsync(_provider, CircuitState.Closed, null, Ct);
        await FailedAsync(cause, DateTimeOffset.UtcNow.AddMinutes(-10));
        await FailedAsync(ProviderFailureCause.Timeout, DateTimeOffset.UtcNow.AddMinutes(-5));
        (await AboutAsync(_provider)).ShouldBe([$"{cause} Critical"]);

        await circuits.PauseAsync(_provider, reason, TimeSpan.FromMinutes(5), Ct);
        (await circuits.ClaimAccountAlertAsync(_provider, reason, TimeSpan.FromHours(24), Ct)).ShouldBeTrue();
        await SaveProviderAsync(credential: null); // another change says nothing about the credential
        (await AboutAsync(_provider)).ShouldBe([$"{cause} Critical"]);
        (await circuits.ClaimAccountAlertAsync(_provider, reason, TimeSpan.FromHours(24), Ct)).ShouldBeFalse();
        await SaveProviderAsync("a-new-credential");
        (await circuits.ClaimAccountAlertAsync(_provider, reason, TimeSpan.FromHours(24), Ct)).ShouldBeTrue(); // the webhook hears if this one fails too
        await SaveProviderAsync("another-credential"); // the same without a pause
        (await circuits.ClaimAccountAlertAsync(_provider, reason, TimeSpan.FromHours(24), Ct)).ShouldBeTrue();
        (await AboutAsync(_provider)).ShouldBeEmpty();
        (await circuits.GetOpenAsync([_provider], Ct)).ShouldBeEmpty(); // the next request tries it
    }

    [Fact]
    public async Task An_unusable_account_is_gone_when_the_provider_answers_again()
    {
        await FailedAsync(ProviderFailureCause.OutOfCredit, DateTimeOffset.UtcNow.AddMinutes(-10));
        await UsageAsync(DateTimeOffset.UtcNow.AddMinutes(-20), RequestOutcome.Success);
        await UsageAsync(DateTimeOffset.UtcNow.AddMinutes(-5), RequestOutcome.ProviderError);
        (await AboutAsync(_provider)).ShouldBe(["OutOfCredit Critical"]);
        await UsageAsync(DateTimeOffset.UtcNow.AddMinutes(-1), RequestOutcome.Success);
        (await AboutAsync(_provider)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_credential_keeps_a_circuit_an_operator_opened()
    {
        await SendAsync(HttpMethod.Post, $"/api/ops/providers/{_provider}/circuit", new { state = "Open" }, HttpStatusCode.NoContent);
        await SaveProviderAsync("a-new-credential");
        (await AboutAsync(_provider)).ShouldBe(["CircuitOpen Critical"]);
    }

    private Task<JsonNode> SaveProviderAsync(string? credential) => SendAsync(HttpMethod.Put, $"/api/providers/{_provider}", new
    {
        name = Name("p"), baseUrl = "https://provider.test/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu", timeoutSeconds = 20, isEnabled = true, credential,
    });

    private Task FailedAsync(ProviderFailureCause cause, DateTimeOffset at) => DbAsync(db =>
    {
        db.FailedAttempts.Add(new FailedAttempt { FirstSeen = at, LastSeen = at, ProviderAccountId = _provider, ProviderName = Name("p"), Cause = cause, StatusCode = 401, Count = 1 });
        return db.SaveChangesAsync(Ct);
    });

    private Task UsageAsync(DateTimeOffset at, RequestOutcome outcome) => DbAsync(db =>
    {
        db.UsageRecords.Add(new UsageRecord { RequestId = "req_" + Guid.NewGuid().ToString("N"), Timestamp = at, RequestedModel = "m", ProviderAccountId = _provider, Outcome = outcome, StatusCode = 200 });
        return db.SaveChangesAsync(Ct);
    });

    [Fact]
    public async Task A_route_and_a_rule_without_a_working_target_are_critical_until_one_works()
    {
        var model = await ModelAsync(Name("m"));
        var route = await RouteAsync(Name("route"), model);
        var rule = await RuleAsync(Name("rule"), Name("route"));
        (await AboutAsync(route)).ShouldBeEmpty();

        await SetEnabledAsync(model, false);
        (await AboutAsync(route)).ShouldBe(["RouteFails Critical"]);
        (await AboutAsync(rule)).ShouldBe(["RuleFails Critical"]);

        await SetEnabledAsync(model, true);
        (await AboutAsync(route)).ShouldBeEmpty();
        (await AboutAsync(rule)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Unlisted_models_are_one_item_per_provider_that_names_what_fails_because_of_them()
    {
        var used = await ModelAsync(Name("used"));
        var unused = await ModelAsync(Name("unused"));
        var route = await RouteAsync(Name("route"), used);
        await DbAsync(db => db.ModelDeployments.Where(m => m.Id == used || m.Id == unused)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.UpstreamMissingSince, DateTimeOffset.UtcNow), Ct));

        (await AboutAsync(_provider)).ShouldBe(["ModelsUnlisted Critical"]);
        var item = (await AllAsync(_client)).Single(i => Id(i) == _provider);
        item["models"]!.AsArray().Select(m => m!.GetValue<string>()).ShouldBe([Name("used")]); // the other one is not used by anything
        item["failing"]!.AsArray().Select(m => m!.GetValue<string>()).ShouldBe([Name("route")]);
        (await AboutAsync(route)).ShouldBeEmpty(); // named above, not counted twice

        await SendAsync(HttpMethod.Post, $"/api/models/{used}/acknowledge-unlisted", new { acknowledged = true });
        (await AboutAsync(_provider)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_model_that_retires_is_a_notice_from_60_days_before_and_a_warning_from_30()
    {
        var passed = await ModelAsync(Name("passed"), retiresOn: InDays(-3));
        var near = await ModelAsync(Name("near"), retiresOn: InDays(28));
        var later = await ModelAsync(Name("later"), retiresOn: InDays(50));
        var far = await ModelAsync(Name("far"), retiresOn: InDays(70));
        var off = await ModelAsync(Name("off"), enabled: false, retiresOn: InDays(5));

        (await AboutAsync(passed)).ShouldBe(["ModelRetiring Warning"]);
        (await AboutAsync(near)).ShouldBe(["ModelRetiring Warning"]);
        (await AboutAsync(later)).ShouldBe(["ModelRetiring Notice"]);
        (await AboutAsync(far)).ShouldBeEmpty();
        (await AboutAsync(off)).ShouldBeEmpty();

        await SetEnabledAsync(near, false);
        (await AboutAsync(near)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Enabled_models_without_a_price_are_one_notice_per_provider()
    {
        var first = await ModelAsync(Name("b"), priced: false);
        var second = await ModelAsync(Name("a"), priced: false);
        await ModelAsync(Name("off"), enabled: false, priced: false);
        await ModelAsync(Name("free")); // a price of 0 is a price

        var item = (await AllAsync(_client)).Single(i => Id(i) == _provider);
        $"{item["kind"]} {item["severity"]}".ShouldBe("ModelsUnpriced Notice");
        item["models"]!.AsArray().Select(m => m!.GetValue<string>()).ShouldBe([Name("a"), Name("b")]);

        await SetEnabledAsync(first, false);
        await SetEnabledAsync(second, false);
        (await AboutAsync(_provider)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_rule_whose_owner_is_gone_needs_a_new_one_and_a_rule_that_misses_a_model_says_which()
    {
        await ModelAsync(Name("m"));
        var orphan = await RuleAsync(Name("orphan"), Name("m"), "Team", _organisation.Team);
        var partly = await RuleAsync(Name("partly"), Name("m"), "Team", _organisation.Team); // broken below: a global one would be in other tests' exports
        (await AboutAsync(orphan)).ShouldBeEmpty();

        await DbAsync(async db =>
        {
            await db.RoutingRules.Where(r => r.Id == orphan).ExecuteUpdateAsync(s => s.SetProperty(r => r.ScopeIds, new List<Guid> { Guid.NewGuid() }), Ct);
            db.RoutingRuleTargets.Add(new RoutingRuleTarget { RoutingRuleId = partly, Model = Name("gone"), Weight = 1 });
            await db.SaveChangesAsync(Ct);
        });

        (await AboutAsync(orphan)).ShouldBe(["RuleNeedsOwner Warning"]);
        var item = (await AllAsync(_client)).Single(i => Id(i) == partly);
        $"{item["kind"]} {item["severity"]} {item["models"]![0]}".ShouldBe($"RuleMissesModel Warning {Name("gone")}");

        await SendAsync(HttpMethod.Delete, $"/api/routing-rules/{orphan}", null, HttpStatusCode.NoContent);
        (await AboutAsync(orphan)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_key_that_expires_within_14_days_is_a_warning_until_it_is_rotated()
    {
        var soon = await KeyAsync(_organisation.Team, 3);
        var later = await KeyAsync(_organisation.Team, 30);
        var never = await KeyAsync(_organisation.Team, null);

        (await AboutAsync(soon)).ShouldBe(["KeyExpiring Warning"]);
        (await AboutAsync(later)).ShouldBeEmpty();
        (await AboutAsync(never)).ShouldBeEmpty();

        var rotated = await SendAsync(HttpMethod.Post, $"/api/keys/{soon}/rotate", new { mode = "Grace24Hours", expiresAt = DateTimeOffset.UtcNow.AddYears(1) });
        (await AboutAsync(soon)).ShouldBeEmpty();
        (await AboutAsync(Id(rotated["key"]!))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_budget_alert_is_critical_only_while_the_budget_is_used_up_and_gone_once_acknowledged()
    {
        var budget = Id(await SendAsync(HttpMethod.Post, "/api/budgets", new
        {
            scope = "Team", scopeId = _organisation.Team, limitUsd = 10, period = "Monthly", alertThresholds = new[] { 80, 100 }, isActive = true,
        }, HttpStatusCode.Created));
        var period = BudgetPeriods.GetWindow(BudgetPeriod.Monthly, DateTimeOffset.UtcNow).Start;
        AlertEvent Alert(int threshold, DateTimeOffset start) => new()
        {
            BudgetId = budget, Scope = BudgetScope.Team, ScopeId = _organisation.Team, PeriodStart = start, ThresholdPercent = threshold, SpentUsd = 10, LimitUsd = 10,
            Timestamp = DateTimeOffset.UtcNow,
        };
        var (usedUp, passed80, earlier) = (Alert(100, period), Alert(80, period), Alert(100, period.AddMonths(-2)));
        await DbAsync(async db =>
        {
            db.AlertEvents.AddRange(usedUp, passed80, earlier);
            await db.SaveChangesAsync(Ct);
        });

        (await AboutAsync(usedUp.Id)).ShouldBe(["BudgetAlert Critical"]);
        (await AboutAsync(passed80.Id)).ShouldBe(["BudgetAlert Warning"]);
        (await AboutAsync(earlier.Id)).ShouldBe(["BudgetAlert Warning"]);

        await SendAsync(HttpMethod.Post, $"/api/alerts/{usedUp.Id}/acknowledge", null, HttpStatusCode.NoContent);
        (await AboutAsync(usedUp.Id)).ShouldBeEmpty();
    }

    // ---- order and access ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_most_severe_comes_first()
    {
        await ModelAsync(Name("unpriced"), priced: false);
        await KeyAsync(_organisation.Team, 3);
        await RouteAsync(Name("route"), await ModelAsync(Name("off"), enabled: false));

        string[] order = ["Critical", "Warning", "Notice"];
        var ranks = (await AllAsync(_client)).Select(i => Array.IndexOf(order, i["severity"]!.GetValue<string>())).ToList();
        ranks.ShouldBe(ranks.Order());
        ranks.Distinct().Count().ShouldBe(3);
    }

    [Fact]
    public async Task A_department_admin_gets_only_the_keys_and_budget_alerts_of_their_departments()
    {
        var other = await fixture.OrganisationAsync(_client);
        var (mine, theirs) = (await KeyAsync(_organisation.Team, 3), await KeyAsync(other.Team, 3));
        await RouteAsync(Name("route"), await ModelAsync(Name("off"), enabled: false));
        var alerts = new[] { _organisation.Team, other.Team }.Select(team => new AlertEvent
        {
            BudgetId = Guid.NewGuid(), Scope = BudgetScope.Team, ScopeId = team, PeriodStart = DateTimeOffset.UtcNow, ThresholdPercent = 80, SpentUsd = 8, LimitUsd = 10,
            Timestamp = DateTimeOffset.UtcNow,
        }).ToArray();
        await DbAsync(async db =>
        {
            db.AlertEvents.AddRange(alerts);
            await db.SaveChangesAsync(Ct);
        });

        using var departmentAdmin = await fixture.ClientAsync("department-admin", _organisation.Code);
        (await AllAsync(departmentAdmin)).Select(Id).ShouldBe([alerts[0].Id, mine]);
        (await AboutAsync(theirs)).ShouldHaveSingleItem(); // it exists, for those who may see it

        foreach (var role in new[] { "viewer", "team-admin" })
        {
            using var reader = await fixture.ClientAsync(role, _organisation.Code);
            using var refused = await reader.GetAsync("/api/attention", Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }
    }
}

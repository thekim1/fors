using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Catalog.Pricing;
using Fors.AdminApi.Common;
using Fors.AdminApi.RoutingRules;
using Fors.AdminApi.Settings;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.AdminApi.Tests;

/// <summary>
/// Two administrators at once (docs/admin-api.md, <i>Simultaneous changes</i>): nobody's change disappears unseen, and a name is
/// given out once. The database is shared, so everything a test made is removed after it.
/// </summary>
public sealed class SimultaneousEditTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private HttpClient _one = null!;
    private HttpClient _two = null!;
    private (Guid Department, Guid Team, string Code) _org;

    public async ValueTask InitializeAsync()
    {
        _one = await fixture.ClientAsync();
        _two = await fixture.ClientAsync();
        _org = await fixture.OrganisationAsync(_one);
    }

    public async ValueTask DisposeAsync()
    {
        await DbAsync(async db =>
        {
            await db.RoutingRules.Where(r => EF.Functions.ILike(r.Name, $"%{_id}%")).ExecuteDeleteAsync(CancellationToken.None);
            await db.RouteAliases.Where(r => EF.Functions.ILike(r.Name, $"%{_id}%")).ExecuteDeleteAsync(CancellationToken.None);
            await db.ModelDeployments.Where(m => EF.Functions.ILike(m.Name, $"%{_id}%")).ExecuteDeleteAsync(CancellationToken.None);
            await db.ProviderAccounts.Where(p => p.Name.Contains(_id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.TrustedProxies, new List<string>()).SetProperty(s => s.PiiExceptions, new List<string>()), CancellationToken.None);
            return await db.EmailSettings.ExecuteDeleteAsync(CancellationToken.None);
        });
        _one.Dispose();
        _two.Dispose();
    }

    // ---- an edit does not overwrite another ----------------------------------------------------------------

    [Fact]
    public async Task The_second_editor_is_told_instead_of_undoing_the_first()
    {
        var provider = await CreateAsync("/api/providers", Provider());
        var url = $"/api/providers/{Id(provider)}";
        var opened = Version(provider);

        var first = await PutAsync(_one, url, Provider(timeout: 300), opened);
        var refused = await PutAsync(_two, url, Provider(display: "New name"), opened, HttpStatusCode.Conflict);

        refused["code"]!.GetValue<string>().ShouldBe("changed_meanwhile");
        refused["detail"]!.GetValue<string>().ShouldContain("nothing was saved");
        refused["version"]!.GetValue<int>().ShouldBe(Version(first));
        refused["changedBy"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
        refused["changedAt"]!.GetValue<DateTimeOffset>().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-5));
        (await FindAsync("/api/providers", Id(provider)))["timeoutSeconds"]!.GetValue<int>().ShouldBe(300);

        // With the new values, the change is saved.
        var saved = await PutAsync(_two, url, Provider(timeout: 300, display: "New name"), Version(first));
        (saved["timeoutSeconds"]!.GetValue<int>(), saved["displayName"]!.GetValue<string>()).ShouldBe((300, "New name"));
        Version(saved).ShouldBe(Version(first) + 1);
    }

    public static TheoryData<string> Forms =>
        ["provider", "model", "route", "routing-rule", "key", "budget", "department", "team", "integration", "data-key", "department-email",
            "network", "personal-data", "retention", "email"];

    /// <summary>Every form: an old version is refused, no version saves as before, and each save gives the next version.</summary>
    [Theory, MemberData(nameof(Forms))]
    public async Task Every_form_is_saved_only_to_the_version_it_showed(string form)
    {
        var (url, body, version) = await OpenAsync(form);

        var saved = await PutAsync(_one, url, body("first"), version);
        Version(saved).ShouldBe(version + 1);
        var refused = await PutAsync(_two, url, body("second"), version, HttpStatusCode.Conflict);
        refused["code"]!.GetValue<string>().ShouldBe("changed_meanwhile");

        // A script that knows nothing of versions.
        Version(await PutAsync(_two, url, body("third"), null)).ShouldBe(version + 2);
        await PutAsync(_one, url, body("fourth"), version + 1, HttpStatusCode.Conflict);
        await PutAsync(_one, url, body("fourth"), version + 2);
    }

    /// <summary>A new PUT must take a version, or be a switch or a single value, where the last one to save is right.</summary>
    [Fact]
    public void Every_put_takes_a_version()
    {
        var without = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("PUT") == true)
            .Select(e => e.Metadata.GetMetadata<IAcceptsMetadata>()!.RequestType!)
            .Where(t => t.GetProperty(nameof(EditRequest.Version)) is null);

        without.ShouldBe([typeof(RoutingRuleEnabledRequest), typeof(RequestLogSettingsRequest), typeof(BrandingRequest), typeof(LogoRequest)], ignoreOrder: true);
    }

    [Fact]
    public async Task One_settings_form_does_not_turn_down_another()
    {
        var network = await GetAsync("/api/settings/network");
        var personalData = await GetAsync("/api/settings/personal-data");
        var retention = await GetAsync("/api/settings/retention");

        await PutAsync(_one, "/api/settings/network", new { trustedProxies = new[] { "192.0.2.1" } }, Version(network));
        await PutAsync(_one, "/api/settings/personal-data", new { filters = Array.Empty<object>(), exceptions = new[] { "*@umea.se" } }, Version(personalData));
        await PutAsync(_one, "/api/settings/retention", new { usageRetentionDays = 365, auditRetentionDays = 365 }, Version(retention));
    }

    /// <summary>Who changed it is in the audit log, which only gateway admins read.</summary>
    [Fact]
    public async Task A_department_admin_is_not_told_who_changed_it()
    {
        var team = await FindAsync("/api/teams", _org.Team);
        using var department = await fixture.ClientAsync("department-admin", _org.Code);
        var url = $"/api/teams/{_org.Team}";
        await PutAsync(_one, url, Team("Renamed"), Version(team));

        var refused = await PutAsync(department, url, Team("Mine"), Version(team), HttpStatusCode.Conflict);

        refused["code"]!.GetValue<string>().ShouldBe("changed_meanwhile");
        refused.AsObject().ContainsKey("changedBy").ShouldBeFalse();
    }

    [Fact]
    public async Task Of_two_saved_at_the_same_instant_one_is_refused()
    {
        var provider = await CreateAsync("/api/providers", Provider());
        var version = Version(provider);
        for (var i = 0; i < 20; i++)
        {
            var answers = await Task.WhenAll(new[] { _one, _two }.Select((client, n) => StatusAsync(client, HttpMethod.Put, $"/api/providers/{Id(provider)}", Provider(timeout: 10 + (i * 2) + n), version)));

            answers.ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true, $"attempt {i}");
            version++;
        }
    }

    // ---- what is not a form's --------------------------------------------------------------------------------

    /// <summary>A price, a draining switch and what the nightly check reads are not in the form; the details the price list fills in are.</summary>
    [Fact]
    public async Task Jobs_turn_down_an_open_form_only_when_they_changed_what_it_shows()
    {
        var name = "claude-" + _id;
        var provider = await CreateAsync("/api/providers", Provider(type: "Anthropic"));
        var model = await CreateAsync("/api/models", Model(provider, name, contextWindow: 200000));
        var url = $"/api/models/{Id(model)}";
        await ListPriceAsync(name, """{"cost":{"input":5,"output":25}}""");
        (await FindAsync("/api/models", Id(model)))["currentPrice"].ShouldNotBeNull();
        await PostAsync($"/api/providers/{Id(provider)}/drain", new { drained = true });

        Version(await FindAsync("/api/providers", Id(provider))).ShouldBe(Version(provider));
        var saved = await PutAsync(_one, url, Model(provider, name, contextWindow: 200000, description: "Mine"), Version(model));
        (await FindAsync("/api/models", Id(model)))["currentPrice"].ShouldNotBeNull();

        await ListPriceAsync(name, """{"tool_call":true,"cost":{"input":5,"output":25}}""");

        await PutAsync(_one, url, Model(provider, name, contextWindow: 200000, description: "Mine too"), Version(saved), HttpStatusCode.Conflict);
    }

    /// <summary>The nightly check reads the providers' lists for a while. What it found is saved also when a form was saved meanwhile, and both stand.</summary>
    [Fact]
    public async Task What_a_job_observed_is_saved_beside_an_edit()
    {
        var provider = await CreateAsync("/api/providers", Provider());
        var model = await CreateAsync("/api/models", Model(provider, "m-" + _id));
        await using var scope = fixture.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetRequiredService<AdminContext>();
        var read = await job.Db.ModelDeployments.SingleAsync(m => m.Id == Id(model), Ct);

        await PutAsync(_one, $"/api/models/{Id(model)}", Model(provider, "m-" + _id, description: "Edited"), Version(model));
        read.UpstreamMissingSince = DateTimeOffset.UtcNow;
        await job.SaveObservedAsync(Ct);

        var now = await FindAsync("/api/models", Id(model));
        (now["description"]!.GetValue<string>(), now["unlistedSince"] is not null, Version(now)).ShouldBe(("Edited", true, Version(model) + 1));
    }

    // ---- a name is given out once ------------------------------------------------------------------------------

    [Theory]
    [InlineData("routing-rules")]
    [InlineData("routes")]
    [InlineData("models")]
    [InlineData("providers")]
    public async Task Of_two_created_with_the_same_name_one_is_refused(string kind)
    {
        var provider = await CreateAsync("/api/providers", Provider("base"));
        var model = await CreateAsync("/api/models", Model(provider, "target-" + _id));
        object Body(int attempt, bool upper)
        {
            var name = $"same-{attempt}-{_id}";
            var other = upper && kind != "providers" ? name.ToUpperInvariant() : name; // a provider's name is lower case
            return kind switch
            {
                "routing-rules" => Rule(other),
                "routes" => Route(model, other),
                "models" => Model(provider, other),
                _ => new { name = other, baseUrl = "https://p.example/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu" },
            };
        }

        for (var i = 0; i < 20; i++)
        {
            var answers = await Task.WhenAll(StatusAsync(_one, HttpMethod.Post, $"/api/{kind}", Body(i, false)), StatusAsync(_two, HttpMethod.Post, $"/api/{kind}", Body(i, true)));

            answers.ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true, $"attempt {i}");
        }
    }

    /// <summary>A model cannot be taken away in the instant a rule starts using it.</summary>
    [Fact]
    public async Task A_name_does_not_disappear_from_under_a_new_rule()
    {
        var provider = await CreateAsync("/api/providers", Provider());
        for (var i = 0; i < 20; i++)
        {
            var name = $"used-{i}-{_id}";
            var model = await CreateAsync("/api/models", Model(provider, name));

            var answers = await Task.WhenAll(
                StatusAsync(_one, HttpMethod.Post, "/api/routing-rules", Rule($"rule-{i}-{_id}", name, enabled: true)),
                StatusAsync(_two, HttpMethod.Delete, $"/api/models/{Id(model)}", null));

            // Either the rule was first, and the model is in use, or the model was gone when the rule was checked.
            (answers[0], answers[1]).ShouldBeOneOf((HttpStatusCode.Created, HttpStatusCode.Conflict), (HttpStatusCode.BadRequest, HttpStatusCode.NoContent));
        }
    }

    [Fact]
    public async Task An_import_changes_the_model_and_the_route_of_that_name_whatever_its_case()
    {
        var provider = await CreateAsync("/api/providers", Provider());
        var model = await CreateAsync("/api/models", Model(provider, "case-" + _id));
        var route = await CreateAsync("/api/routes", Route(model, "alias-" + _id));
        var upper = ("case-" + _id).ToUpperInvariant();
        var providerName = provider["name"]!.GetValue<string>();

        await PostAsync("/api/ops/config/import", new
        {
            providers = Array.Empty<object>(),
            models = new[] { new { providerName, configuration = Model(provider, upper, description: "Imported"), prices = Array.Empty<object>() } },
            routes = new[] { new { name = ("alias-" + _id).ToUpperInvariant(), kind = "Chat", isEnabled = true, targets = new[] { new { modelName = upper, priority = 0, weight = 1 } } } },
        });

        (await FindAsync("/api/models", Id(model)))["description"]!.GetValue<string>().ShouldBe("Imported");
        (await FindAsync("/api/routes", Id(route)))["name"]!.GetValue<string>().ShouldBe(("alias-" + _id).ToUpperInvariant());
        (await DbAsync(db => db.ModelDeployments.CountAsync(m => EF.Functions.ILike(m.Name, "case-" + _id), Ct))).ShouldBe(1);
        (await DbAsync(db => db.RouteAliases.CountAsync(r => EF.Functions.ILike(r.Name, "alias-" + _id), Ct))).ShouldBe(1);
    }

    /// <summary>A gateway that reloads as soon as it is told must find the change.</summary>
    [Fact]
    public async Task The_gateways_are_told_when_the_change_can_be_read()
    {
        var bus = new ReadingBus(async () => await DbAsync(db => db.ProviderAccounts.AnyAsync(p => p.Name == "p-" + _id, CancellationToken.None)));
        await using var factory = fixture.Derive(b => b.ConfigureTestServices(s => s.AddSingleton<IInvalidationBus>(bus)));
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.RoleHeader, "gateway-admin");
        await client.WithXsrfTokenAsync();

        using var created = await client.PostAsJsonAsync("/api/providers", Provider(), Ct);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        bus.Seen.ShouldNotBeEmpty();
        bus.Seen.ShouldAllBe(found => found);
    }

    private sealed class ReadingBus(Func<Task<bool>> read) : IInvalidationBus
    {
        public List<bool> Seen { get; } = [];

        public async Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken) => Seen.Add(await read());

        public IDisposable Subscribe(Action<InvalidationKind> handler) => new MemoryStream();
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private object Provider(string prefix = "p", int timeout = 100, string? display = null, string type = "OpenAI") => new
    {
        name = $"{prefix}-{_id}", baseUrl = "https://p.example/v1", type, authMode = type == "Anthropic" ? "XApiKeyHeader" : "Bearer", residency = "Eu",
        timeoutSeconds = timeout, isEnabled = true, displayName = display,
    };

    private static object Model(JsonNode provider, string name, int? contextWindow = null, string? description = null) => new
    {
        providerId = Id(provider), name, upstreamModel = name, kind = "Chat", parameterProfile = "Standard", isEnabled = true, contextWindow, description,
        features = Array.Empty<string>(),
    };

    private static object Route(JsonNode model, string name, string? description = null) => new
    {
        name, kind = "Chat", isEnabled = true, description, targets = new[] { new { modelId = Id(model), priority = 0, weight = 1 } },
    };

    private static object Rule(string name, string model = "none", bool enabled = false) => new
    {
        name, scope = "Global", isEnabled = enabled, priority = 0, condition = (string?)null, chain = !enabled,
        targets = new[] { new { model, weight = 1 } }, fallbacks = Array.Empty<string>(),
    };

    private object Team(string name) => new { departmentId = _org.Department, name, isActive = true };

    /// <summary>What the form of this kind shows: where it is saved, a body with a text in one of its fields, and the version.</summary>
    private async Task<(string Url, Func<string, object> Body, int Version)> OpenAsync(string form)
    {
        async Task<(string, Func<string, object>, int)> NewAsync(string url, Func<string, object> body, Func<JsonNode, JsonNode>? item = null)
        {
            var created = await CreateAsync(url, body("new"));
            created = item?.Invoke(created) ?? created;
            Version(created).ShouldBe(1);
            return ($"{url}/{Id(created)}", body, 1);
        }

        async Task<(string, Func<string, object>, int)> SettingsAsync(string url, Func<string, object> body) => (url, body, Version(await GetAsync(url)));

        switch (form)
        {
            case "provider": return await NewAsync("/api/providers", text => Provider(display: text));
            case "model" or "route":
                var provider = await CreateAsync("/api/providers", Provider());
                if (form == "model") { return await NewAsync("/api/models", text => Model(provider, "m-" + _id, description: text)); }
                var models = new[] { await CreateAsync("/api/models", Model(provider, "a-" + _id)), await CreateAsync("/api/models", Model(provider, "b-" + _id)) };
                // Only the targets change: they are rows of their own.
                return await NewAsync("/api/routes", text => Route(models[text is "new" or "second" or "fourth" ? 0 : 1], "r-" + _id));
            case "routing-rule": return await NewAsync("/api/routing-rules", text => Rule("rule-" + _id, text));
            case "key":
                return await NewAsync("/api/keys", text => new
                {
                    teamId = _org.Team, name = text, allowedModels = Array.Empty<string>(), allowedResidencies = Array.Empty<string>(), piiPolicy = "Block",
                }, created => created["key"]!);
            case "budget":
                return await NewAsync("/api/budgets", text => new { scope = "Team", scopeId = _org.Team, limitUsd = 10 + text.Length, period = "Monthly", alertThresholds = new[] { 80 + text[0] % 10 }, isActive = true });
            case "department": return await NewAsync("/api/departments", text => new { name = text, costCenterCode = "c" + _id, isActive = true });
            case "team": return ($"/api/teams/{_org.Team}", Team, Version(await FindAsync("/api/teams", _org.Team)));
            case "integration": return await NewAsync("/api/integrations", text => new { name = "i-" + _id, description = text, ownerTeamId = _org.Team });
            case "data-key": return await NewAsync("/api/data-access/keys", text => new { name = "d-" + _id, description = text, permissions = new[] { "usage.aggregate" } }, created => created["key"]!);
            case "department-email": return await SettingsAsync($"/api/departments/{_org.Department}/email", text => new { enabled = false, addresses = new[] { text + "@umea.se" } });
            case "network": return await SettingsAsync("/api/settings/network", text => new { trustedProxies = new[] { "192.0.2." + text.Length } });
            case "personal-data": return await SettingsAsync("/api/settings/personal-data", text => new { filters = Array.Empty<object>(), exceptions = new[] { text + "@umea.se" } });
            case "retention": return await SettingsAsync("/api/settings/retention", text => new { usageRetentionDays = 365, auditRetentionDays = 365 });
            case "email":
                return await SettingsAsync("/api/settings/email", text => new
                {
                    enabled = false, host = text + ".umea.test", port = 587, security = "StartTls", fromAddress = "fors@umea.se", recipients = Array.Empty<object>(),
                });
            default: throw new ArgumentOutOfRangeException(nameof(form), form, null);
        }
    }

    private async Task ListPriceAsync(string model, string entry)
    {
        AdminFixture.ModelListJson = """{"anthropic":{"models":{"MODEL":ENTRY}}}""".Replace("MODEL", model, StringComparison.Ordinal).Replace("ENTRY", entry, StringComparison.Ordinal);
        await fixture.Services.GetRequiredService<ModelListService>().GetAsync(Ct, reload: true);
        var sync = fixture.Services.GetRequiredService<ModelListSync>();
        await sync.RunOnceAsync(Ct);
        sync.Status().Error.ShouldBeNull();
    }

    private static Guid Id(JsonNode item) => item["id"]!.GetValue<Guid>();

    private static int Version(JsonNode item) => item["version"]!.GetValue<int>();

    private async Task<T> DbAsync<T>(Func<GatewayDbContext, Task<T>> read)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, object? body, int? version)
    {
        var json = body is null ? null : System.Text.Json.JsonSerializer.SerializeToNode(body)!.AsObject();
        if (version is not null) { json!["version"] = version; }
        return new HttpRequestMessage(method, url) { Content = json is null ? null : JsonContent.Create(json) };
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string url, object? body, int? version = null)
    {
        using var request = Request(method, url, body, version);
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private static async Task<JsonNode> PutAsync(HttpClient client, string url, object body, int? version, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = Request(HttpMethod.Put, url, body, version);
        using var response = await client.SendAsync(request, Ct);
        return await AdminFixture.ReadAsync(response, expected);
    }

    private async Task<JsonNode> CreateAsync(string url, object body)
    {
        using var response = await _one.PostAsJsonAsync(url, body, Ct);
        return await AdminFixture.ReadAsync(response, HttpStatusCode.Created);
    }

    private async Task PostAsync(string url, object body)
    {
        using var response = await _one.PostAsJsonAsync(url, body, Ct);
        await AdminFixture.ReadAsync(response);
    }

    private async Task<JsonNode> GetAsync(string url)
    {
        using var response = await _one.GetAsync(url, Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private async Task<JsonNode> FindAsync(string url, Guid id) => (await GetAsync(url)).AsArray().Single(i => Id(i!) == id)!;
}

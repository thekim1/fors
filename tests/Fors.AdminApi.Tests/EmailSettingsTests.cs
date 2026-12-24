using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Notifications;
using Fors.Domain;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

public sealed class EmailSettingsTests(AdminFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/settings/email";
    private const string Password = "hemligt-lösenord";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        await ResetAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await ResetAsync();
        _client.Dispose();
    }

    private async Task ResetAsync()
    {
        fixture.Emails.Sent.Clear();
        fixture.Emails.Answer = FakeEmailSender.Accept;
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().EmailSettings.ExecuteDeleteAsync(CancellationToken.None);
    }

    private static object List(string name = "Drift", string[]? addresses = null, string[]? topics = null, Guid? id = null) =>
        new { id, name, addresses = addresses ?? ["drift@umea.se"], topics = topics ?? ["Providers"] };

    private static JsonObject Settings(Action<JsonObject>? change = null)
    {
        var body = System.Text.Json.JsonSerializer.SerializeToNode(new
        {
            enabled = true, host = "smtp.umea.test", port = 587, security = "StartTls", userName = "fors", password = Password,
            fromAddress = "fors@umea.se", consoleUrl = "https://fors.umea.test/", recipients = new[] { List() },
        })!.AsObject();
        change?.Invoke(body);
        return body;
    }

    private async Task<JsonNode> SaveAsync(JsonObject body)
    {
        using var response = await _client.PutAsJsonAsync(Url, body, Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private async Task<string[]> RefusedAsync(JsonObject body, string path = Url)
    {
        using var response = path == Url ? await _client.PutAsJsonAsync(path, body, Ct) : await _client.PostAsJsonAsync(path, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        text.ShouldNotContain(Password);
        return [.. JsonNode.Parse(text)!["errors"]!.AsObject().Select(e => e.Key.ToUpperInvariant())];
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("viewer", 403)]
    [InlineData("department-admin", 403)]
    public async Task Only_gateway_admins_see_or_change_them(string? role, int status)
    {
        using var client = await fixture.ClientAsync(role);
        using var read = await client.GetAsync(Url, Ct);
        ((int)read.StatusCode).ShouldBe(status);
        using var write = await client.PutAsJsonAsync(Url, Settings(), Ct);
        ((int)write.StatusCode).ShouldBe(status);
        using var test = await client.PostAsJsonAsync(Url + "/test", Settings(b => b["to"] = "x@umea.se"), Ct);
        ((int)test.StatusCode).ShouldBe(status);
        fixture.Emails.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task They_are_off_until_set_and_round_trip_without_the_password()
    {
        using var first = await _client.GetAsync(Url, Ct);
        var empty = await AdminFixture.ReadAsync(first);
        (empty["enabled"]!.GetValue<bool>(), empty["port"]!.GetValue<int>(), empty["security"]!.GetValue<string>()).ShouldBe((false, 587, "StartTls"));

        await SaveAsync(Settings(b => b["recipients"] = new JsonArray(System.Text.Json.JsonSerializer.SerializeToNode(
            List(" Drift ", [" drift@umea.se ", "DRIFT@umea.se", "anna@skelleftea.se"], ["Budgets", "Providers", "Budgets"])))));
        using var read = await _client.GetAsync(Url, Ct);
        var text = await read.Content.ReadAsStringAsync(Ct);
        text.ShouldNotContain(Password);
        var saved = JsonNode.Parse(text)!;
        saved["passwordSet"]!.GetValue<bool>().ShouldBeTrue();
        saved["consoleUrl"]!.GetValue<string>().ShouldBe("https://fors.umea.test");
        var list = saved["recipients"]!.AsArray().Single()!;
        list["name"]!.GetValue<string>().ShouldBe("Drift");
        list["addresses"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["drift@umea.se", "anna@skelleftea.se"]);
        list["topics"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["Providers", "Budgets"]);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var stored = (await db.EmailSettings.AsNoTracking().SingleAsync(Ct)).EncryptedPassword!;
        stored.ShouldNotContain(Password);
        scope.ServiceProvider.GetRequiredService<EmailPasswordProtector>().Unprotect(stored).Value.ShouldBe(Password);

        // The log says where mail goes, not to whom, and never the password.
        var audit = await db.AuditLog.Where(a => a.EntityId == EmailSettingsService.AuditId).OrderByDescending(a => a.Id).FirstAsync(Ct);
        audit.Details!.ShouldContain("skelleftea.se");
        audit.Details!.ShouldNotContain("anna");
        audit.Details!.ShouldNotContain(Password);
        audit.Details!.ShouldNotContain(stored[..20]);
    }

    [Fact]
    public async Task A_list_keeps_its_id_and_an_unknown_id_is_not_taken_over()
    {
        var id = (await SaveAsync(Settings()))["recipients"]![0]!["id"]!.GetValue<Guid>();
        var unknown = Guid.NewGuid();
        var lists = (await SaveAsync(Settings(b => b["recipients"] = System.Text.Json.JsonSerializer.SerializeToNode(
            new[] { List("Nytt namn", id: id), List("Annan", id: unknown) }))))["recipients"]!.AsArray();
        lists[0]!["id"]!.GetValue<Guid>().ShouldBe(id);
        lists[1]!["id"]!.GetValue<Guid>().ShouldNotBe(unknown);
    }

    [Fact]
    public async Task The_stored_password_only_goes_to_the_server_and_user_it_was_saved_for()
    {
        await SaveAsync(Settings());
        await SaveAsync(Settings(b => { b["password"] = null; b["fromAddress"] = "gateway@umea.se"; })); // kept

        foreach (var (field, value) in new (string, JsonNode)[] { ("host", "evil.test"), ("port", 2525), ("userName", "annan") })
        {
            JsonObject Changed() => Settings(b => { b["password"] = null; b[field] = value.DeepClone(); });
            (await RefusedAsync(Changed())).ShouldBe(["PASSWORD"]);
            var test = Changed();
            test["to"] = "x@umea.se";
            (await RefusedAsync(test, Url + "/test")).ShouldBe(["PASSWORD"]);
        }

        fixture.Emails.Sent.ShouldBeEmpty();
        // Without a user name nothing signs in, so the password goes too.
        (await SaveAsync(Settings(b => { b["password"] = null; b["userName"] = " "; })))["passwordSet"]!.GetValue<bool>().ShouldBeFalse();
        (await RefusedAsync(Settings(b => b["password"] = null))).ShouldBe(["PASSWORD"]);
    }

    [Fact]
    public async Task Each_mistake_is_reported_at_its_field()
    {
        (await RefusedAsync(Settings(b =>
        {
            b["host"] = "https://smtp.umea.se:587";
            b["security"] = "None";
            b["fromAddress"] = "Fors <fors@umea.se>";
            b["consoleUrl"] = "javascript:alert(1)";
            b["recipients"] = System.Text.Json.JsonSerializer.SerializeToNode(new[]
            {
                List(), List(" "), List(addresses: []), List(addresses: ["a@umea.se", "b@umea.se\r\nBcc: c@evil.test"]), List(topics: []),
            });
        }))).ShouldBe(["HOST", "SECURITY", "FROMADDRESS", "CONSOLEURL", "RECIPIENTS[1].NAME", "RECIPIENTS[2].ADDRESSES", "RECIPIENTS[3].ADDRESSES", "RECIPIENTS[4].TOPICS"], ignoreOrder: true);

        void Empty(JsonObject b) { b["host"] = ""; b["fromAddress"] = ""; b["userName"] = null; b["password"] = null; b["recipients"] = new JsonArray(); }
        (await RefusedAsync(Settings(Empty))).ShouldBe(["HOST", "FROMADDRESS"], ignoreOrder: true);
        await SaveAsync(Settings(b => { Empty(b); b["enabled"] = false; })); // switched off it may be unfinished
        await SaveAsync(Settings(b => b["recipients"] = new JsonArray())); // only departments with recipients of their own
    }

    [Fact]
    public async Task A_test_uses_the_values_on_the_page_and_tells_how_the_server_answered()
    {
        fixture.Emails.Answer = _ => new EmailResult(false, EmailFailure.SignInRefused, 535);
        using var refused = await _client.PostAsJsonAsync(Url + "/test", Settings(b => b["to"] = " anna@umea.se "), Ct);
        var answer = await AdminFixture.ReadAsync(refused);
        (answer["sent"]!.GetValue<bool>(), answer["failure"]!.GetValue<string>(), answer["statusCode"]!.GetValue<int>()).ShouldBe((false, "SignInRefused", 535));

        var (server, message) = fixture.Emails.Sent.Single();
        server.ShouldBe(new EmailServer("smtp.umea.test", 587, EmailSecurity.StartTls, "fors", Password, "fors@umea.se"));
        server.ToString().ShouldNotContain(Password);
        message.To.ShouldBe(["anna@umea.se"]);
        message.Body.ShouldContain("https://fors.umea.test/\n");
        (await RefusedAsync(Settings(b => b["to"] = "anna"), Url + "/test")).ShouldBe(["TO"]);
    }
}

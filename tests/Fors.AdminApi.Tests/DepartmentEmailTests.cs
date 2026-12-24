using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Notifications;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>A department's own switch and recipients: who sets them, what they are told, and that one department never disturbs another.</summary>
public sealed class DepartmentEmailTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private HttpClient _client = null!;
    private (Guid Department, Guid Team, string Code) _mine;
    private (Guid Department, Guid Team, string Code) _other;

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        await ResetAsync();
        (_mine, _other) = (await fixture.OrganisationAsync(_client), await fixture.OrganisationAsync(_client));
        await DbAsync(async db =>
        {
            db.EmailSettings.Add(new EmailSettings { Enabled = true, Host = "smtp.umea.test", FromAddress = "fors@umea.se", ConsoleUrl = "https://fors.umea.test" });
            await db.SaveChangesAsync(Ct);
        });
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
        await DbAsync(async db =>
        {
            await db.EmailSettings.ExecuteDeleteAsync(CancellationToken.None);
            await db.DepartmentEmails.ExecuteDeleteAsync(CancellationToken.None);
            await db.EmailNotifications.ExecuteDeleteAsync(CancellationToken.None);
        });
    }

    private async Task DbAsync(Func<GatewayDbContext, Task> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private static string Url(Guid department) => $"/api/departments/{department}/email";

    private async Task<JsonNode> SetAsync(Guid department, bool enabled, params string[] addresses)
    {
        using var response = await _client.PutAsJsonAsync(Url(department), new { enabled, addresses }, Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private async Task<JsonNode> GetAsync(Guid department)
    {
        using var response = await _client.GetAsync(Url(department), Ct);
        return await AdminFixture.ReadAsync(response);
    }

    private async Task ExpiringKeyAsync(Guid team, string name)
    {
        using var response = await _client.PostAsJsonAsync("/api/keys", new
        {
            teamId = team, name, expiresAt = DateTimeOffset.UtcNow.AddDays(3), allowedModels = Array.Empty<string>(), allowedResidencies = Array.Empty<string>(), piiPolicy = "Off",
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    /// <summary>The emails of one run.</summary>
    private async Task<List<EmailMessage>> NextAsync()
    {
        fixture.Emails.Sent.Clear();
        await fixture.Services.GetRequiredService<EmailNotifier>().RunOnceAsync(Ct);
        return [.. fixture.Emails.Sent.Select(s => s.Message)];
    }

    [Fact]
    public async Task A_department_admin_sets_their_own_department_and_no_other()
    {
        using var admin = await fixture.ClientAsync("department-admin", _mine.Code);
        var body = new { enabled = true, addresses = new[] { " it@umea.se ", "IT@umea.se", "chef@umea.se" } };
        using var saved = await admin.PutAsJsonAsync(Url(_mine.Department), body, Ct);
        var dto = await AdminFixture.ReadAsync(saved);
        dto["addresses"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["it@umea.se", "chef@umea.se"]);
        (dto["enabled"]!.GetValue<bool>(), dto["serverReady"]!.GetValue<bool>()).ShouldBe((true, true));

        using var read = await admin.GetAsync(Url(_other.Department), Ct);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var write = await admin.PutAsJsonAsync(Url(_other.Department), body, Ct);
        write.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await DbAsync(async db => (await db.DepartmentEmails.AnyAsync(e => e.DepartmentId == _other.Department, Ct)).ShouldBeFalse());

        // Who is emailed is not for those who only read, nor in the audit log.
        foreach (var role in new[] { "viewer", "team-admin" })
        {
            using var reader = await fixture.ClientAsync(role, _mine.Code);
            using var refused = await reader.GetAsync(Url(_mine.Department), Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        await DbAsync(async db =>
        {
            string? details = await db.AuditLog.Where(a => a.EntityType == "Department" && a.EntityId == _mine.Department.ToString()).OrderByDescending(a => a.Id).Select(a => a.Details).FirstAsync(Ct);
            details = details.ShouldNotBeNull();
            details.ShouldContain("umea.se");
            details.ShouldNotContain("it@");
            details.ShouldNotContain("chef");
        });
    }

    [Fact]
    public async Task Off_keeps_the_addresses_and_on_needs_one()
    {
        var empty = await GetAsync(_mine.Department);
        (empty["enabled"]!.GetValue<bool>(), empty["addresses"]!.AsArray().Count).ShouldBe((false, 0));
        await SetAsync(_mine.Department, true, "it@umea.se");
        await SetAsync(_mine.Department, false, "it@umea.se");
        (await GetAsync(_mine.Department))["addresses"]!.AsArray().Count.ShouldBe(1);
        await SetAsync(_mine.Department, false);

        foreach (var addresses in new string[][] { [], ["it"], ["a@umea.se\r\nBcc: b@evil.test"], [.. Enumerable.Range(0, 21).Select(i => $"a{i}@umea.se")] })
        {
            using var refused = await _client.PutAsJsonAsync(Url(_mine.Department), new { enabled = true, addresses }, Ct);
            (await AdminFixture.ReadAsync(refused, HttpStatusCode.BadRequest))["errors"]!.AsObject().Single().Key.ShouldBe("Addresses", StringCompareShould.IgnoreCase);
        }
    }

    [Fact]
    public async Task Each_department_is_told_once_about_its_own_keys_and_budgets_only()
    {
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}");
        await ExpiringKeyAsync(_other.Team, $"annan-{_id}");
        await DbAsync(async db =>
        {
            db.AlertEvents.Add(new AlertEvent
            {
                BudgetId = Guid.NewGuid(), Scope = BudgetScope.Department, ScopeId = _mine.Department, PeriodStart = DateTimeOffset.UtcNow, ThresholdPercent = 80, SpentUsd = 8, LimitUsd = 10,
                Timestamp = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        });
        await SetAsync(_mine.Department, true, "min@umea.se");
        await SetAsync(_other.Department, true, "annan@umea.se");

        var emails = await NextAsync();
        emails.Count.ShouldBe(2);
        var mine = emails.Single(e => e.To.Single() == "min@umea.se");
        mine.Subject.ShouldBe("Fors: 2 things need attention");
        mine.Body.ShouldContain($"Key expires soon: min-{_id}");
        mine.Body.ShouldContain("The department's budget passed 80%");
        mine.Body.ShouldNotContain($"annan-{_id}");
        mine.Body.ShouldContain($"Sent for the department \"Department {_mine.Code}\"");
        emails.Single(e => e.To.Single() == "annan@umea.se").Subject.ShouldBe($"Fors: Key expires soon: annan-{_id}");
        (await GetAsync(_mine.Department))["lastSentAt"].ShouldNotBeNull();

        (await NextAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("off")]
    [InlineData("inactive department")]
    [InlineData("gateway off")]
    public async Task Nothing_is_sent_when_it_is(string state)
    {
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}");
        await SetAsync(_mine.Department, state != "off", "min@umea.se");
        await DbAsync(async db =>
        {
            if (state == "inactive department")
            {
                await db.Departments.Where(d => d.Id == _mine.Department).ExecuteUpdateAsync(s => s.SetProperty(d => d.IsActive, false), Ct);
            }

            if (state == "gateway off")
            {
                await db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.Enabled, false), Ct);
            }
        });
        (await NextAsync()).ShouldBeEmpty();
        (await GetAsync(_mine.Department))["serverReady"]!.GetValue<bool>().ShouldBe(state != "gateway off");
    }

    [Fact]
    public async Task A_refused_address_is_that_departments_problem_only()
    {
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}");
        await SetAsync(_mine.Department, true, "fel@umea.se");
        await SetAsync(_other.Department, true, "annan@umea.se");
        fixture.Emails.Answer = m => m.To.Contains("fel@umea.se") ? new EmailResult(false, EmailFailure.RecipientsRefused, 550) : new EmailResult(true);
        (await NextAsync()).Count.ShouldBe(1);
        (await GetAsync(_mine.Department))["lastFailure"]!.GetValue<string>().ShouldBe("RecipientsRefused");
        await DbAsync(async db => (await db.EmailSettings.SingleAsync(Ct)).LastFailure.ShouldBeNull());

        // The next run is for the others; this one is tried again later.
        await ExpiringKeyAsync(_other.Team, $"annan-{_id}");
        (await NextAsync()).ShouldHaveSingleItem().To.ShouldBe(["annan@umea.se"]);

        // Shown to the department's admins and the gateway's, not to another department's.
        async Task<int> ShownAsync(string role, string? code)
        {
            using var client = await fixture.ClientAsync(role, code);
            using var response = await client.GetAsync("/api/attention", Ct);
            return (await AdminFixture.ReadAsync(response)).AsArray().Count(i => i!["kind"]!.GetValue<string>() == "EmailFailing" && i["id"]!.GetValue<Guid>() == _mine.Department);
        }

        (await ShownAsync("department-admin", _mine.Code), await ShownAsync("gateway-admin", null), await ShownAsync("department-admin", _other.Code)).ShouldBe((1, 1, 0));

        // Saved with the right address: tried at once, and what was not told is still news.
        await SetAsync(_mine.Department, true, "ratt@umea.se");
        (await NextAsync()).ShouldHaveSingleItem().Body.ShouldContain($"min-{_id}");
        (await GetAsync(_mine.Department))["lastFailure"].ShouldBeNull();
    }

    [Fact]
    public async Task A_refused_list_does_not_hold_up_the_departments_nor_look_solved_by_them()
    {
        await DbAsync(async db =>
        {
            var settings = await db.EmailSettings.SingleAsync(Ct);
            settings.Recipients = [new EmailRecipients(Guid.NewGuid(), "Drift", ["fel@umea.se"], [NotificationTopic.Keys])];
            await db.SaveChangesAsync(Ct);
        });
        fixture.Emails.Answer = m => m.To.Contains("fel@umea.se") ? new EmailResult(false, EmailFailure.RecipientsRefused, 550) : new EmailResult(true);
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}");
        await SetAsync(_mine.Department, true, "min@umea.se");
        (await NextAsync()).Count.ShouldBe(2);
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}-2");
        (await NextAsync()).ShouldHaveSingleItem().To.ShouldBe(["min@umea.se"]);
        await DbAsync(async db => (await db.EmailSettings.SingleAsync(Ct)).LastFailure.ShouldBe(EmailFailure.RecipientsRefused));
    }

    [Fact]
    public async Task A_mail_server_that_fails_is_the_gateways_problem_and_is_not_asked_for_every_department()
    {
        await ExpiringKeyAsync(_mine.Team, $"min-{_id}");
        await ExpiringKeyAsync(_other.Team, $"annan-{_id}");
        await SetAsync(_mine.Department, true, "min@umea.se");
        await SetAsync(_other.Department, true, "annan@umea.se");
        fixture.Emails.Answer = _ => new EmailResult(false, EmailFailure.TimedOut);
        (await NextAsync()).Count.ShouldBe(1);
        (await NextAsync()).ShouldBeEmpty();
        (await GetAsync(_mine.Department))["lastFailure"].ShouldBeNull();
        await DbAsync(async db =>
        {
            (await db.EmailSettings.SingleAsync(Ct)).LastFailure.ShouldBe(EmailFailure.TimedOut);
            await db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.LastFailureAt, DateTimeOffset.UtcNow - EmailNotifier.RetryAfter - TimeSpan.FromMinutes(1)), Ct);
        });

        fixture.Emails.Answer = FakeEmailSender.Accept;
        (await NextAsync()).Count.ShouldBe(2);
        await DbAsync(async db => (await db.EmailSettings.SingleAsync(Ct)).LastFailure.ShouldBeNull());
    }
}

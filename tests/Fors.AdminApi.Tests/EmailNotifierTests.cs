using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Attention;
using Fors.AdminApi.Notifications;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Tests;

/// <summary>What is emailed, to whom and how often. Other tests' leftovers also need attention, so each test looks for its own names.</summary>
public sealed class EmailNotifierTests(AdminFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _id = Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _drift = Guid.NewGuid();
    private readonly Guid _ekonomi = Guid.NewGuid();
    private HttpClient _client = null!;

    private string Route => $"trasig-{_id}";

    public async ValueTask InitializeAsync()
    {
        _client = await fixture.ClientAsync();
        await ResetAsync();
        await DbAsync(async db =>
        {
            db.EmailSettings.Add(new EmailSettings
            {
                Enabled = true, Host = "smtp.umea.test", FromAddress = "fors@umea.se", ConsoleUrl = "https://fors.umea.test",
                Recipients =
                [
                    new EmailRecipients(_drift, "Drift", ["drift@umea.se", "jour@umea.se"], [NotificationTopic.Routing, NotificationTopic.Models]),
                    new EmailRecipients(_ekonomi, "Ekonomi", ["ekonomi@umea.se"], [NotificationTopic.Budgets]),
                ],
            });
            await db.SaveChangesAsync(Ct);
        });
        await RunAsync(); // what other tests left behind is told now
        fixture.Emails.Sent.Clear();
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
            await db.EmailNotifications.ExecuteDeleteAsync(CancellationToken.None);
        });
    }

    private async Task DbAsync(Func<GatewayDbContext, Task> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<GatewayDbContext>());
    }

    private async Task<EmailSettings> SettingsAsync()
    {
        EmailSettings settings = null!;
        await DbAsync(async db => settings = await db.EmailSettings.AsNoTracking().SingleAsync(Ct));
        return settings;
    }

    private Task RunAsync() => fixture.Services.GetRequiredService<EmailNotifier>().RunOnceAsync(Ct);

    /// <summary>The emails of one run.</summary>
    private async Task<List<EmailMessage>> NextAsync()
    {
        fixture.Emails.Sent.Clear();
        await RunAsync();
        return [.. fixture.Emails.Sent.Select(s => s.Message)];
    }

    /// <summary>A route whose only target is a disabled model, so it fails.</summary>
    private async Task<Guid> FailingRouteAsync(string name)
    {
        using var provider = await _client.PostAsJsonAsync("/api/providers", new
        {
            name = "p-" + name, baseUrl = "https://provider.test/v1", type = "OpenAI", authMode = "Bearer", residency = "Eu", timeoutSeconds = 10, isEnabled = true,
        }, Ct);
        using var model = await _client.PostAsJsonAsync("/api/models", new
        {
            providerId = Id(await AdminFixture.ReadAsync(provider, HttpStatusCode.Created)), name = "m-" + name, upstreamModel = "up", kind = "Chat", parameterProfile = "Standard", isEnabled = true,
        }, Ct);
        var modelId = Id(await AdminFixture.ReadAsync(model, HttpStatusCode.Created));
        using var route = await _client.PostAsJsonAsync("/api/routes", new { name, kind = "Chat", isEnabled = true, targets = new[] { new { modelId, priority = 0, weight = 1 } } }, Ct);
        var routeId = Id(await AdminFixture.ReadAsync(route, HttpStatusCode.Created));
        await DbAsync(db => db.ModelDeployments.Where(m => m.Id == modelId).ExecuteUpdateAsync(s => s.SetProperty(m => m.IsEnabled, false), Ct));
        return routeId;
    }

    private static Guid Id(JsonNode node) => node["id"]!.GetValue<Guid>();

    [Fact]
    public async Task A_list_is_told_once_about_its_topics_in_one_email()
    {
        await FailingRouteAsync(Route);
        await FailingRouteAsync(Route + "-2");
        var email = (await NextAsync()).ShouldHaveSingleItem();
        email.To.ShouldBe(["drift@umea.se", "jour@umea.se"]); // and nothing to Ekonomi
        email.Subject.ShouldBe("Fors: 2 things need attention");
        email.Body.ShouldContain($"* Route fails: {Route}\n  None of its targets works");
        email.Body.ShouldContain("Open Fors: https://fors.umea.test/\n");
        email.Body.ShouldContain("Sent to the list \"Drift\"");
        (await SettingsAsync()).LastSentAt.ShouldNotBeNull();

        (await NextAsync()).ShouldBeEmpty();
        await FailingRouteAsync(Route + "-3");
        (await NextAsync()).ShouldHaveSingleItem().Subject.ShouldBe($"Fors: Route fails: {Route}-3");
    }

    [Fact]
    public async Task Something_that_comes_and_goes_is_told_again_only_after_a_day()
    {
        var route = await FailingRouteAsync(Route);
        Task EnableAsync(bool enabled) => DbAsync(db => db.RouteAliases.Where(r => r.Id == route).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsEnabled, enabled), Ct));
        Task LastSeenAsync(TimeSpan ago) => DbAsync(db => db.EmailNotifications.Where(n => n.ItemId == route)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.LastSeenAt, DateTimeOffset.UtcNow - ago), Ct));
        (await NextAsync()).Count.ShouldBe(1);

        await EnableAsync(false);
        (await NextAsync()).ShouldBeEmpty();
        await EnableAsync(true);
        (await NextAsync()).ShouldBeEmpty();

        await EnableAsync(false);
        await LastSeenAsync(EmailNotifier.ForgetAfter + TimeSpan.FromHours(1));
        (await NextAsync()).ShouldBeEmpty();
        await DbAsync(async db => (await db.EmailNotifications.AnyAsync(n => n.ItemId == route, Ct)).ShouldBeFalse());
        await EnableAsync(true);
        (await NextAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Something_that_gets_worse_or_grows_is_news()
    {
        var route = await FailingRouteAsync(Route);
        await NextAsync();
        await DbAsync(db => db.EmailNotifications.Where(n => n.ItemId == route).ExecuteUpdateAsync(s => s.SetProperty(n => n.Severity, (int)AttentionSeverity.Warning), Ct));
        (await NextAsync()).Count.ShouldBe(1);
        (await NextAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task What_was_not_delivered_stays_news_and_is_tried_again_later()
    {
        await FailingRouteAsync(Route);
        fixture.Emails.Answer = _ => new EmailResult(false, EmailFailure.ConnectionFailed);
        (await NextAsync()).Count.ShouldBe(1);
        (await SettingsAsync()).LastFailure.ShouldBe(EmailFailure.ConnectionFailed);
        using (var response = await _client.GetAsync("/api/attention", Ct))
        {
            (await AdminFixture.ReadAsync(response)).AsArray().Single(i => i!["kind"]!.GetValue<string>() == "EmailFailing")!["message"]!.GetValue<string>().ShouldBe("ConnectionFailed");
        }

        fixture.Emails.Answer = FakeEmailSender.Accept;
        (await NextAsync()).ShouldBeEmpty(); // not every few minutes against a server that is down
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.LastFailureAt, DateTimeOffset.UtcNow - EmailNotifier.RetryAfter - TimeSpan.FromMinutes(1)), Ct));
        (await NextAsync()).ShouldHaveSingleItem().Body.ShouldContain(Route);
        var settings = await SettingsAsync();
        (settings.LastFailure, settings.LastFailureAt, settings.RunningUntil).ShouldBe((null, null, null));
    }

    [Fact]
    public async Task One_refused_recipient_does_not_repeat_the_email_to_the_others()
    {
        await FailingRouteAsync(Route);
        fixture.Emails.Answer = _ => new EmailResult(true, EmailFailure.RecipientsRefused, 550);
        (await NextAsync()).Count.ShouldBe(1);
        (await SettingsAsync()).LastFailure.ShouldBe(EmailFailure.RecipientsRefused);
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.LastFailureAt, DateTimeOffset.UtcNow.AddHours(-1)), Ct));
        (await NextAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_is_sent_while_off_or_while_another_instance_sends()
    {
        await FailingRouteAsync(Route);
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.Enabled, false), Ct));
        (await NextAsync()).ShouldBeEmpty();
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.Enabled, true).SetProperty(e => e.RunningUntil, DateTimeOffset.UtcNow.AddMinutes(2)), Ct));
        (await NextAsync()).ShouldBeEmpty();
        // That instance was stopped before it was done.
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.RunningUntil, DateTimeOffset.UtcNow.AddMinutes(-2)), Ct));
        (await NextAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_password_the_key_ring_cannot_read_is_reported_and_nothing_is_sent()
    {
        await FailingRouteAsync(Route);
        await DbAsync(db => db.EmailSettings.ExecuteUpdateAsync(s => s.SetProperty(e => e.UserName, "fors").SetProperty(e => e.EncryptedPassword, "skräp"), Ct));
        (await NextAsync()).ShouldBeEmpty();
        (await SettingsAsync()).LastFailure.ShouldBe(EmailFailure.PasswordUnreadable);
    }

    [Fact]
    public void Every_kind_has_a_topic_and_a_text_of_its_own_on_one_line_each()
    {
        var kinds = Enum.GetValues<AttentionKind>();
        foreach (var credential in new[] { true, false })
        {
            var expiring = new AttentionItem(AttentionKind.KeyExpiring, AttentionSeverity.Warning, Guid.NewGuid(), "k", "team", ExpiresAt: DateTimeOffset.UnixEpoch, CredentialKey: credential);
            EmailText.Notification(["a@umea.se"], "Drift", [expiring], null).Body.Contains("ask a gateway admin", StringComparison.Ordinal).ShouldBe(credential);
        }

        kinds.Where(k => EmailText.TopicOf(k) is null).ShouldBe([AttentionKind.EmailFailing]);
        Enum.GetValues<NotificationTopic>().Except(kinds.Select(k => EmailText.TopicOf(k)).OfType<NotificationTopic>()).ShouldBeEmpty();

        var subjects = kinds.Where(k => k != AttentionKind.EmailFailing).Select(k =>
        {
            var item = new AttentionItem(k, AttentionSeverity.Warning, Guid.NewGuid(), "namn\r\nBcc: x@evil.test", "ctx", "msg", ["a\nFAILS NOW", "b"], ["r"], new DateOnly(2027, 3, 1), DateTimeOffset.UnixEpoch);
            var email = EmailText.Notification(["a@umea.se"], "Drift", [item], null);
            email.Subject.ShouldNotContain("\n");
            email.Body.Split('\n').ShouldNotContain(l => l.StartsWith("Bcc", StringComparison.Ordinal) || l.StartsWith("FAILS NOW", StringComparison.Ordinal));
            email.Body.ShouldNotContain("Open Fors");
            return email.Subject;
        }).ToList();
        subjects.ShouldBeUnique();
        subjects.ShouldAllBe(s => !s.Contains("Needs attention"));
    }

    [Fact]
    public void A_long_list_is_cut_and_budgets_have_their_amounts()
    {
        var alert = new Budgets.AlertDto(Guid.NewGuid(), Guid.NewGuid(), BudgetScope.Team, "Team", 80, 81.2m, 1100m, default, default, false);
        var items = Enumerable.Range(0, EmailText.MaxItems + 3).Select(i => new AttentionItem(AttentionKind.BudgetAlert, AttentionSeverity.Critical, Guid.NewGuid(), $"T{i}", Alert: alert)).ToList();
        var body = EmailText.Notification(["a@umea.se"], "Drift", items, null).Body;
        body.ShouldContain("The team's budget passed 80%: 81.20 of 1,100.00 USD. Requests are refused until the period ends or the limit is raised.");
        body.ShouldContain("And 3 more, on the Overview.");
        body.ShouldNotContain($"T{EmailText.MaxItems}\n");
    }
}

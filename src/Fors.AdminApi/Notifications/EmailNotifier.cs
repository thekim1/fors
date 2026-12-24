using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Attention;
using Fors.AdminApi.Common;
using Fors.AdminApi.Common.Jobs;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Notifications;

/// <summary>
/// Emails what is new in <i>Needs attention</i> to the lists that asked for it, and to each department that turned it on about its own keys and
/// budgets: every few minutes, all in one message each. It only reads what the Overview shows, so requests through the gateway are never involved.
/// <list type="bullet">
/// <item>A list is told once about each thing: again only if it gets worse, covers another model, or comes back after
/// <see cref="ForgetAfter"/>. A circuit that opens and closes all day is one email.</item>
/// <item>What could not be delivered is still news, so it is tried again after <see cref="RetryAfter"/>.</item>
/// <item>One admin API instance at a time (<see cref="EmailSettings.RunningUntil"/>). It is a time limit and not a lock in a transaction,
/// since a transaction that fails after the emails are sent would send them again.</item>
/// </list>
/// </summary>
public sealed partial class EmailNotifier(
    IServiceScopeFactory scopes, IEmailSender sender, EmailPasswordProtector passwords, IOptions<AdminOptions> options, TimeProvider time, ILogger<EmailNotifier> logger)
    : ScheduledJob(scopes, time, logger)
{
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(15);

    protected override DateTimeOffset? Schedule(DateTimeOffset now) =>
        options.Value.EmailNotificationMinutes is > 0 and var minutes ? now.AddMinutes(minutes) : null;

    /// <summary>Who is told in one email, about which of the items that are for them.</summary>
    /// <param name="Id">What it is remembered under: the list's id or the department's.</param>
    private sealed record Audience(Guid Id, int Addresses, IReadOnlyList<AttentionItem> Items, Func<IReadOnlyList<AttentionItem>, EmailMessage> Compose, DepartmentEmail? Department = null);

    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<GatewayDbContext>();
        var settings = await db.EmailSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        var now = Now;
        var justFailed = settings?.LastFailureAt > now - RetryAfter;
        if (settings is not { Enabled: true } || (justFailed && !IsAboutRecipients(settings.LastFailure)))
        {
            return;
        }

        // A list that is refused waits; the departments do not wait for it, nor for each other.
        var lists = justFailed ? [] : settings.Recipients;
        var retry = now - RetryAfter;
        var departments = await db.DepartmentEmails.AsNoTracking().Where(e => e.Enabled && (e.LastFailureAt == null || e.LastFailureAt <= retry))
            .Join(db.Departments.Where(d => d.IsActive), e => e.DepartmentId, d => d.Id, (e, d) => new { Email = e, d.Name, d.CostCenterCode })
            .OrderBy(d => d.Name).ToListAsync(ct);
        if (lists.Count + departments.Count == 0)
        {
            return;
        }

        // Longer than every email to a server that never answers.
        var until = now + ((lists.Count + departments.Count + 1) * (SmtpEmailSender.Timeout + TimeSpan.FromSeconds(5))) + TimeSpan.FromMinutes(1);
        if (await db.EmailSettings.Where(s => s.RunningUntil == null || s.RunningUntil < now)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RunningUntil, until), ct) == 0)
        {
            return; // another instance is at it
        }

        try
        {
            var ctx = services.GetRequiredService<AdminContext>();
            var attention = services.GetRequiredService<AttentionService>();
            List<Audience> audiences = [];
            if (lists.Count > 0)
            {
                ctx.ActAsSystem();
                var items = await attention.ListAsync(ct);
                audiences.AddRange(lists.Select(list => new Audience(list.Id, list.Addresses.Count,
                    [.. items.Where(i => EmailText.TopicOf(i.Kind) is { } topic && list.Topics.Contains(topic))],
                    news => EmailText.Notification(list.Addresses, list.Name, news, settings.ConsoleUrl))));
            }

            foreach (var d in departments)
            {
                ctx.ActAsDepartment(d.CostCenterCode); // sees what its department admins see, and nothing else
                audiences.Add(new Audience(d.Email.DepartmentId, d.Email.Addresses.Count,
                    [.. (await attention.ListAsync(ct)).Where(i => EmailText.TopicOf(i.Kind) is not null)],
                    news => EmailText.ForDepartment(d.Email.Addresses, d.Name, news, settings.ConsoleUrl), d.Email));
            }

            await NotifyAsync(db, settings, audiences, ct);
        }
        finally
        {
            await db.EmailSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.RunningUntil, (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    /// <summary>Whether a failure is about one email's recipients. Any other is the mail server's, and stops everyone's.</summary>
    private static bool IsAboutRecipients(EmailFailure? failure) => failure is EmailFailure.RecipientsRefused or EmailFailure.MessageRefused;

    private async Task NotifyAsync(GatewayDbContext db, EmailSettings settings, List<Audience> audiences, CancellationToken ct)
    {
        var now = Now;
        var told = await db.EmailNotifications.ToListAsync(ct);
        var existing = settings.Recipients.Select(r => r.Id).Concat(await db.DepartmentEmails.Select(e => e.DepartmentId).ToListAsync(ct)).ToHashSet();
        var forgotten = told.Where(n => n.LastSeenAt < now - ForgetAfter || !existing.Contains(n.RecipientsId)).ToHashSet();
        db.EmailNotifications.RemoveRange(forgotten);

        EmailFailure? failure = null; // the mail server's or a list's; a department has its own
        bool sent = false, sentToList = false;
        var password = passwords.Unprotect(settings.EncryptedPassword);
        var server = password.State == Security.StoredSecretState.Unreadable ? null
            : new EmailServer(settings.Host, settings.Port, settings.Security, settings.UserName, password.Value, settings.FromAddress);
        foreach (var audience in audiences)
        {
            var known = told.Where(n => n.RecipientsId == audience.Id && !forgotten.Contains(n)).ToDictionary(n => (n.Kind, n.ItemId));
            List<AttentionItem> news = [];
            foreach (var item in audience.Items)
            {
                if (known.TryGetValue((item.Kind.ToString(), item.Id), out var before))
                {
                    before.LastSeenAt = now;
                }

                if (before is null || (int)item.Severity > before.Severity || item.Models?.Except(before.Models, StringComparer.Ordinal).Any() == true)
                {
                    news.Add(item);
                }
            }

            await db.SaveChangesAsync(ct);
            // Without a server there is nothing to try for the others; what they were not told stays news.
            if (news.Count == 0 || (failure is not null && !IsAboutRecipients(failure)))
            {
                continue;
            }

            var result = server is null ? new EmailResult(false, EmailFailure.PasswordUnreadable) : await sender.SendAsync(server, audience.Compose(news), ct);
            if (audience.Department is { } department && (result.Sent || IsAboutRecipients(result.Failure)))
            {
                await SaveAsync(db, department, result, now);
            }
            else
            {
                failure = result.Failure ?? failure;
            }

            if (!result.Sent)
            {
                continue;
            }

            sent = true;
            sentToList |= audience.Department is null;
            foreach (var item in news)
            {
                var key = (item.Kind.ToString(), item.Id);
                if (!known.TryGetValue(key, out var row))
                {
                    row = new EmailNotification { RecipientsId = audience.Id, Kind = key.Item1, ItemId = item.Id };
                    db.EmailNotifications.Add(row);
                }

                row.Severity = Math.Max(row.Severity, (int)item.Severity);
                row.Models = [.. row.Models.Union(item.Models ?? [], StringComparer.Ordinal)];
                row.NotifiedAt = row.LastSeenAt = now;
            }

            await db.SaveChangesAsync(CancellationToken.None); // sent is sent
            LogSent(logger, news.Count, audience.Addresses);
        }

        if (sent)
        {
            await db.EmailSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSentAt, now), ct);
        }

        // An email to a department shows that the server works, not that a list's recipients do. An administrator who saved the settings
        // meanwhile starts afresh.
        if (failure is not null || sentToList || (sent && !IsAboutRecipients(settings.LastFailure)))
        {
            var at = failure is null ? (DateTimeOffset?)null : now;
            await db.EmailSettings.Where(s => s.UpdatedAt == settings.UpdatedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastFailure, failure).SetProperty(s => s.LastFailureAt, at), ct);
        }
    }

    /// <summary>What happened to a department's email; not its failure when someone saved other recipients meanwhile.</summary>
    private static async Task SaveAsync(GatewayDbContext db, DepartmentEmail department, EmailResult result, DateTimeOffset now)
    {
        var row = db.DepartmentEmails.Where(e => e.DepartmentId == department.DepartmentId);
        if (result.Sent)
        {
            await row.ExecuteUpdateAsync(set => set.SetProperty(e => e.LastSentAt, now), CancellationToken.None);
        }

        var at = result.Failure is null ? (DateTimeOffset?)null : now;
        await row.Where(e => e.UpdatedAt == department.UpdatedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.LastFailure, result.Failure).SetProperty(e => e.LastFailureAt, at), CancellationToken.None);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Emailed {Count} things that need attention to a list of {Addresses} addresses")]
    private static partial void LogSent(ILogger logger, int count, int addresses);
}

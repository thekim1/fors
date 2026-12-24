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
/// Emails what is new in <i>Needs attention</i> to the lists that asked for it, every few minutes and all in one message per list. It only
/// reads what the Overview shows, so requests through the gateway are never involved.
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

    /// <summary>Longer than every list with a server that never answers.</summary>
    private static readonly TimeSpan MaxRun = (EmailSettingsLimits.MaxLists + 1) * SmtpEmailSender.Timeout + TimeSpan.FromMinutes(1);

    protected override DateTimeOffset? Schedule(DateTimeOffset now) =>
        options.Value.EmailNotificationMinutes is > 0 and var minutes ? now.AddMinutes(minutes) : null;

    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<GatewayDbContext>();
        var settings = await db.EmailSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        var now = Now;
        if (settings is not { Enabled: true, Recipients.Count: > 0 } || settings.LastFailureAt > now - RetryAfter)
        {
            return;
        }

        var until = now + MaxRun;
        if (await db.EmailSettings.Where(s => s.RunningUntil == null || s.RunningUntil < now)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RunningUntil, until), ct) == 0)
        {
            return; // another instance is at it
        }

        try
        {
            var ctx = services.GetRequiredService<AdminContext>();
            ctx.ActAsSystem();
            await NotifyAsync(db, settings, await services.GetRequiredService<AttentionService>().ListAsync(ct), ct);
        }
        finally
        {
            await db.EmailSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.RunningUntil, (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    private async Task NotifyAsync(GatewayDbContext db, EmailSettings settings, IReadOnlyList<AttentionItem> items, CancellationToken ct)
    {
        var now = Now;
        var told = await db.EmailNotifications.ToListAsync(ct);
        var forgotten = told.Where(n => n.LastSeenAt < now - ForgetAfter || settings.Recipients.All(r => r.Id != n.RecipientsId)).ToHashSet();
        db.EmailNotifications.RemoveRange(forgotten);

        EmailFailure? failure = null;
        var sent = false;
        var password = passwords.Unprotect(settings.EncryptedPassword);
        var server = password.State == Security.StoredSecretState.Unreadable ? null
            : new EmailServer(settings.Host, settings.Port, settings.Security, settings.UserName, password.Value, settings.FromAddress);
        foreach (var list in settings.Recipients)
        {
            var known = told.Where(n => n.RecipientsId == list.Id && !forgotten.Contains(n)).ToDictionary(n => (n.Kind, n.ItemId));
            List<AttentionItem> news = [];
            foreach (var item in items.Where(i => EmailText.TopicOf(i.Kind) is { } topic && list.Topics.Contains(topic)))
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
            // Without a server there is nothing to try for the lists after the first; what they were not told stays news.
            if (news.Count == 0 || failure is not (null or EmailFailure.RecipientsRefused or EmailFailure.MessageRefused))
            {
                continue;
            }

            var result = server is null ? new EmailResult(false, EmailFailure.PasswordUnreadable)
                : await sender.SendAsync(server, EmailText.Notification(list.Addresses, list.Name, news, settings.ConsoleUrl), ct);
            failure = result.Failure ?? failure;
            if (!result.Sent)
            {
                continue;
            }

            sent = true;
            foreach (var item in news)
            {
                var key = (item.Kind.ToString(), item.Id);
                if (!known.TryGetValue(key, out var row))
                {
                    row = new EmailNotification { RecipientsId = list.Id, Kind = key.Item1, ItemId = item.Id };
                    db.EmailNotifications.Add(row);
                }

                row.Severity = Math.Max(row.Severity, (int)item.Severity);
                row.Models = [.. row.Models.Union(item.Models ?? [], StringComparer.Ordinal)];
                row.NotifiedAt = row.LastSeenAt = now;
            }

            await db.SaveChangesAsync(CancellationToken.None); // sent is sent
            LogSent(logger, news.Count, list.Addresses.Count);
        }

        if (sent)
        {
            await db.EmailSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSentAt, now), ct);
        }

        // An administrator who saved the settings meanwhile starts afresh.
        if (sent || failure is not null)
        {
            var at = failure is null ? (DateTimeOffset?)null : now;
            await db.EmailSettings.Where(s => s.UpdatedAt == settings.UpdatedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastFailure, failure).SetProperty(s => s.LastFailureAt, at), ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Emailed {Count} things that need attention to a list of {Addresses} addresses")]
    private static partial void LogSent(ILogger logger, int count, int addresses);
}

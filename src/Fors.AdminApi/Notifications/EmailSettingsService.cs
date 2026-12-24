using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.AdminApi.Security;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Notifications;

/// <summary>The mail server and the lists of recipients (the single <see cref="EmailSettings"/> row). Gateway admins only.</summary>
public sealed class EmailSettingsService(AdminContext ctx, EmailPasswordProtector passwords, IEmailSender sender)
{
    /// <summary>The audit entries' entity id, beside the gateway settings' own.</summary>
    public const string AuditId = "email";

    public async Task<EmailSettingsDto> GetAsync(CancellationToken ct) => Dto(await ctx.Db.EmailSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new EmailSettings());

    public async Task<EmailSettingsDto> SetAsync(EmailSettingsRequest input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var settings = await ctx.Db.EmailSettings.SingleOrDefaultAsync(ct);
        if (settings is null)
        {
            // Production creates the row in app-roles.sql; development databases may lack it.
            settings = new EmailSettings();
            ctx.Db.EmailSettings.Add(settings);
        }

        await ctx.EnsureUnchangedAsync(settings.Version, input.Version, AuditEntities.Settings, AuditId, ct);
        var password = PasswordFor(settings, input);
        var before = EmailSettingsAudit.Of(settings);
        settings.Enabled = input.Enabled;
        settings.Host = input.Host.Trim();
        settings.Port = input.Port;
        settings.Security = input.Security;
        settings.UserName = Trimmed(input.UserName);
        if (settings.UserName is null || input.Password is { Length: 0 })
        {
            settings.EncryptedPassword = null;
        }
        else if (input.Password is not null)
        {
            settings.EncryptedPassword = passwords.Protect(password!);
        }

        settings.FromAddress = input.FromAddress.Trim();
        settings.ConsoleUrl = Trimmed(input.ConsoleUrl)?.TrimEnd('/');
        // An id the row does not have is not taken over: it could be one that notifications are kept under.
        var ids = settings.Recipients.Select(r => r.Id).ToHashSet();
        settings.Recipients = [.. input.Recipients.Select(r => new EmailRecipients(
            r.Id is { } id && ids.Contains(id) ? id : Guid.NewGuid(), r.Name.Trim(),
            [.. r.Addresses.Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)], [.. r.Topics.Distinct().Order()]))];
        settings.UpdatedAt = ctx.Now;
        settings.LastFailure = null;
        settings.LastFailureAt = null;
        try
        {
            await ctx.SaveAsync(AuditActions.Update, AuditEntities.Settings, AuditId, before, EmailSettingsAudit.Of(settings), [], ct);
        }
        catch (DbUpdateException)
        {
            throw EditVersions.Changed(); // two saved at once
        }

        return Dto(settings);
    }

    public async Task<EmailTestDto> TestAsync(EmailTestRequest input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var stored = await ctx.Db.EmailSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new EmailSettings();
        var server = new EmailServer(input.Host.Trim(), input.Port, input.Security, Trimmed(input.UserName), PasswordFor(stored, input), input.FromAddress.Trim());
        var result = await sender.SendAsync(server, EmailText.Test(input.To.Trim(), Trimmed(input.ConsoleUrl)?.TrimEnd('/')), ct);
        await ctx.AuditAsync(AuditActions.Run, AuditEntities.Settings, AuditId, new { EmailTest = result.Sent ? "sent" : "failed", server.Host }, ct);
        return new EmailTestDto(result.Sent, result.Failure, result.StatusCode);
    }

    /// <summary>
    /// The password to use with the request's server: the typed one, else the stored one. The stored one is only ever sent to the server
    /// and user it was saved for, so changing the address cannot send it elsewhere.
    /// </summary>
    private string? PasswordFor(EmailSettings stored, EmailServerRequest input)
    {
        if (Trimmed(input.UserName) is not { } user)
        {
            return null;
        }

        if (input.Password is { Length: > 0 } typed)
        {
            return typed;
        }

        if (input.Password is not null || stored.EncryptedPassword is null)
        {
            throw Refuse("Enter the password for this user name, or leave the user name empty.");
        }

        if (!string.Equals(stored.Host, input.Host.Trim(), StringComparison.OrdinalIgnoreCase) || stored.Port != input.Port || stored.UserName != user)
        {
            throw Refuse("Enter the password again when you change the server, port or user name. The stored password is never sent to a new address.");
        }

        var password = passwords.Unprotect(stored.EncryptedPassword);
        return password.State == StoredSecretState.Readable ? password.Value : throw Refuse("The stored password can no longer be read. Enter it again.");
    }

    private static ApiFaultException Refuse(string message) => ApiFaultException.Validation(new Dictionary<string, string[]> { ["password"] = [message] });

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static EmailSettingsDto Dto(EmailSettings s) => new(
        s.Enabled, s.Host, s.Port, s.Security, s.UserName, s.EncryptedPassword is not null, s.FromAddress, s.ConsoleUrl,
        [.. s.Recipients.Select(r => new EmailRecipientsDto(r.Id, r.Name, r.Addresses, r.Topics))], s.UpdatedAt, s.LastSentAt, s.LastFailure, s.LastFailureAt, s.Version);
}

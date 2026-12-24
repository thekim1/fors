using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Notifications;

/// <summary>A department's own email notifications, for its department admins and the gateway admins. The mail server is <see cref="EmailSettingsService"/>'s.</summary>
public sealed class DepartmentEmailService(AdminContext ctx)
{
    public async Task<DepartmentEmailDto> GetAsync(Guid departmentId, CancellationToken ct)
    {
        await EnsureVisibleAsync(departmentId, ct);
        return await DtoAsync(await ctx.Db.DepartmentEmails.AsNoTracking().SingleOrDefaultAsync(e => e.DepartmentId == departmentId, ct) ?? new DepartmentEmail(), ct);
    }

    public async Task<DepartmentEmailDto> SetAsync(Guid departmentId, DepartmentEmailRequest input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnsureVisibleAsync(departmentId, ct);
        var email = await ctx.Db.DepartmentEmails.SingleOrDefaultAsync(e => e.DepartmentId == departmentId, ct);
        if (email is null)
        {
            email = new DepartmentEmail { DepartmentId = departmentId };
            ctx.Db.DepartmentEmails.Add(email);
        }

        await ctx.EnsureUnchangedAsync(email.Version, input.Version, null, null, ct); // the audit entries are the department's
        var before = DepartmentEmailAudit.Of(email);
        email.Enabled = input.Enabled;
        email.Addresses = [.. input.Addresses.Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        email.UpdatedAt = ctx.Now;
        email.LastFailure = null;
        email.LastFailureAt = null;
        try
        {
            await ctx.SaveAsync(AuditActions.Update, AuditEntities.Department, departmentId, before, DepartmentEmailAudit.Of(email), [], ct);
        }
        catch (DbUpdateException)
        {
            throw EditVersions.Changed(); // two saved at once
        }

        return await DtoAsync(email, ct);
    }

    private async Task EnsureVisibleAsync(Guid departmentId, CancellationToken ct)
    {
        if (!await ctx.Departments().AnyAsync(d => d.Id == departmentId, ct))
        {
            throw NotFound.Department();
        }
    }

    private async Task<DepartmentEmailDto> DtoAsync(DepartmentEmail e, CancellationToken ct) =>
        new(e.Enabled, e.Addresses, await ctx.Db.EmailSettings.AnyAsync(s => s.Enabled, ct), e.UpdatedAt, e.LastSentAt, e.LastFailure, e.LastFailureAt, e.Version);
}

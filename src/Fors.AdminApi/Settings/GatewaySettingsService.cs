using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Common;
using Fors.AdminApi.Security;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Networking;
using Fors.Domain.Pii;
using Fors.Domain.Usage;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Settings;

/// <summary>Gateway-wide settings (the single <see cref="GatewaySettings"/> row). Gateway admins only.</summary>
public sealed class GatewaySettingsService(AdminContext ctx, RetentionService retention, AdminClientAddresses addresses)
{
    /// <summary>How long logging every request stays on when switched on with a time limit.</summary>
    public static readonly TimeSpan RequestLogDuration = TimeSpan.FromHours(24);

    public async Task<RequestLogSettingsDto> GetRequestLogAsync(CancellationToken ct) => RequestLogDto(await ReadAsync(ct));

    public async Task<RequestLogSettingsDto> SetRequestLogAsync(RequestLogSettingsRequest input, CancellationToken ct)
    {
        var settings = await ChangeAsync(RequestLogSettingsAudit.Of, s =>
        {
            s.LogAllRequests = input.LogAllRequests;
            s.LogAllRequestsUntil = input.LogAllRequests && !input.NoTimeLimit ? ctx.Now + RequestLogDuration : null;
        }, null, null, [InvalidationKind.Config], ct); // the gateways read the switch with the catalogue
        return RequestLogDto(settings);
    }

    private RequestLogSettingsDto RequestLogDto(GatewaySettings s)
    {
        var active = s.LogsAllRequestsAt(ctx.Now);
        return new RequestLogSettingsDto(active, active ? s.LogAllRequestsUntil : null, s.UpdatedAt);
    }

    public async Task<RetentionSettingsDto> GetRetentionAsync(CancellationToken ct) => RetentionDto(await ReadAsync(ct));

    public async Task<RetentionSettingsDto> SetRetentionAsync(RetentionSettingsRequest input, CancellationToken ct)
    {
        var settings = await ChangeAsync(RetentionSettingsAudit.Of, s =>
        {
            s.UsageRetentionDays = input.UsageRetentionDays;
            s.AuditRetentionDays = input.AuditRetentionDays;
        }, s => s.RetentionVersion++, input.Version, [], ct); // no gateway cache holds these; budget spend reads UsageRetainedFrom, which only the retention job moves
        return RetentionDto(settings);
    }

    public async Task<RetentionSettingsDto> RunRetentionAsync(CancellationToken ct)
    {
        if (!retention.TryTrigger())
        {
            throw new ApiFaultException(409, "The clean-up is already running.");
        }

        await ctx.AuditAsync(AuditActions.Run, AuditEntities.Settings, GatewaySettings.SingletonId, new { Retention = "run" }, ct);
        return await GetRetentionAsync(ct);
    }

    private RetentionSettingsDto RetentionDto(GatewaySettings s)
    {
        var now = ctx.Now;
        var cutoff = RetentionPolicy.UsageCutoff(now, s.UsageRetentionDays);
        return new RetentionSettingsDto(s.UsageRetentionDays, s.AuditRetentionDays, s.UsageRetainedFrom,
            s.UsageRetainedFrom is { } kept && kept > cutoff ? kept : cutoff,
            s.AuditRetentionDays is { } days ? now.AddDays(-days) : null,
            retention.Enabled, retention.NextRunAt(now), retention.IsRunning, s.RetentionLastRunAt, s.RetentionLastRunDeleted, s.RetentionLastRunError, s.RetentionVersion);
    }

    public async Task<NetworkSettingsDto> GetNetworkAsync(HttpContext http, CancellationToken ct) => NetworkDto(await ReadAsync(ct), http);

    public async Task<NetworkSettingsDto> SetNetworkAsync(HttpContext http, NetworkSettingsRequest input, CancellationToken ct)
    {
        NetworkRanges.Normalize(input.TrustedProxies, out var proxies);
        var settings = await ChangeAsync(NetworkSettingsAudit.Of, s => s.TrustedProxies = proxies, s => s.NetworkVersion++, input.Version,
            [InvalidationKind.Config], ct); // the gateways read trusted proxies with the catalogue
        addresses.Invalidate();
        return NetworkDto(settings, http);
    }

    private static NetworkSettingsDto NetworkDto(GatewaySettings settings, HttpContext http)
    {
        var forwarded = http.Request.Headers[ClientAddresses.ForwardedForHeader].ToString();
        return new NetworkSettingsDto(settings.TrustedProxies, settings.UpdatedAt,
            new ObservedConnectionDto(http.Connection.RemoteIpAddress is { } remote ? NetworkRanges.Normalize(remote).ToString() : null,
                string.IsNullOrWhiteSpace(forwarded) ? null : forwarded[..Math.Min(forwarded.Length, 500)]), settings.NetworkVersion);
    }

    public async Task<PiiSettingsDto> GetPiiAsync(CancellationToken ct) => PiiDto(await ReadAsync(ct));

    public async Task<PiiSettingsDto> SetPiiAsync(PiiSettingsRequest input, CancellationToken ct)
    {
        var settings = await ChangeAsync(PiiSettingsAudit.Of, s =>
        {
            s.PiiFilters = [.. input.ToFilters()];
            s.PiiExceptions = [.. input.ToExceptions()];
        }, s => s.PiiVersion++, input.Version, [InvalidationKind.Config], ct); // the gateways compile the filters with the catalogue
        return PiiDto(settings);
    }

    /// <summary>What the detector finds in a text with these filters, exactly as the gateway would.</summary>
    public static PiiTestDto TestPii(PiiTestRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = PiiDetector.Canonical(input.Text);
        var matches = PiiDetector.Detect(text, filters: PiiFilterSet.Create(input.ToFilters(), input.ToExceptions()));
        return new PiiTestDto(
            [.. matches.Select(m => new PiiTestMatchDto(m.Filter?.Name ?? m.Category.ToString()!, text.Substring(m.Start, m.Length), m.RecordOnly))],
            PiiDetector.Redact(text, matches));
    }

    private static PiiSettingsDto PiiDto(GatewaySettings s) =>
        new(Enum.GetValues<PiiCategory>(), [.. s.PiiFilters.Select(PiiFilterDto.Of)], s.PiiExceptions, s.UpdatedAt, s.PiiVersion);

    /// <summary>The settings row, or the defaults while none has been saved.</summary>
    private async Task<GatewaySettings> ReadAsync(CancellationToken ct) =>
        await ctx.Db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new GatewaySettings();

    /// <summary>
    /// Applies <paramref name="change"/> to the settings row (created on the first change) and saves it with an audit entry
    /// of the <paramref name="snapshot"/> before and after.
    /// </summary>
    /// <param name="raise">Raises the version of the form the change came from and returns the one it had; null for a switch, which has none.</param>
    /// <param name="expected">The version the form showed (<see cref="EditRequest.Version"/>).</param>
    private async Task<GatewaySettings> ChangeAsync<TAudit>(Func<GatewaySettings, TAudit> snapshot, Action<GatewaySettings> change,
        Func<GatewaySettings, int>? raise, int? expected, IReadOnlyCollection<InvalidationKind> kinds, CancellationToken ct)
    {
        var settings = await ctx.Db.Settings.SingleOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new GatewaySettings();
            ctx.Db.Settings.Add(settings);
        }

        var before = snapshot(settings);
        if (raise is not null)
        {
            // The audit entries are of all the settings, so they do not say who changed this form.
            await ctx.EnsureUnchangedAsync(raise(settings), expected, null, null, ct);
        }

        change(settings);
        settings.UpdatedAt = ctx.Now;
        try
        {
            await ctx.SaveAsync(AuditActions.Update, AuditEntities.Settings, GatewaySettings.SingletonId, before, snapshot(settings), kinds, ct);
        }
        catch (DbUpdateException)
        {
            throw EditVersions.Changed(); // two saved at once
        }

        return settings;
    }
}

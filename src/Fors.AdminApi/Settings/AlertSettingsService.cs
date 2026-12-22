using Fors.AdminApi.Common;
using Fors.AdminApi.Operations;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Settings;

/// <summary>
/// The alert webhook as the gateway has it. It is a deployment setting whose address can hold a secret, so the admin API neither knows
/// nor shows the address: it asks the gateway whether there is one, and to send a test.
/// </summary>
public sealed class AlertSettingsService(AdminContext ctx, GatewayOperationsClient gateway)
{
    public async Task<AlertSettingsDto> GetAsync(CancellationToken ct)
    {
        var alerts = (await gateway.ReadAsync(ct))?.Alerts;
        return new AlertSettingsDto(alerts?.Configured, alerts?.Format);
    }

    public async Task<AlertTestDto> TestAsync(CancellationToken ct)
    {
        var result = await gateway.TestAlertAsync(ct)
            ?? throw new ApiFaultException(502, "The gateway could not be reached, or it runs an earlier version.");
        if (!result.Configured)
        {
            throw new ApiFaultException(409, "The gateway has no alert webhook. Set FORS_ALERT_WEBHOOK_URL first.");
        }

        await ctx.AuditAsync(AuditActions.Run, AuditEntities.Settings, GatewaySettings.SingletonId, new { AlertTest = result.Delivered ? "delivered" : "failed" }, ct);
        return new AlertTestDto(result.Delivered, result.StatusCode);
    }
}

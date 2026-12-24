using System.Net.WebSockets;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Gateway.Requests;
using Fors.Gateway.Routing;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Realtime;

/// <summary>Runs live sessions, and counts the open ones per key across all instances (<see cref="RealtimeOptions.MaxSessionsPerKey"/>).</summary>
public sealed partial class RealtimeSessions(
    IRealtimeSessionRegistry registry,
    BudgetService budgets,
    RequestAccounting accounting,
    GatewayMetrics metrics,
    IHostApplicationLifetime lifetime,
    TimeProvider time,
    ILogger<GatewayRequestHandler> logger)
{
    // Logs under the GatewayRequestHandler category, like the request stages: operators set that category's level
    // (Logging__LogLevel__Fors.Gateway.Requests.GatewayRequestHandler, docs/runbook.md) to see every request.

    /// <summary>Takes a slot for a session; false when the key has all of its slots in use. The slot expires by itself if this instance dies.</summary>
    internal async Task<bool> TryOpenSlotAsync(Guid keyId, string sessionId, RealtimeOptions settings, CancellationToken ct)
    {
        if (settings.MaxSessionsPerKey <= 0)
        {
            return true;
        }

        try
        {
            return await registry.TryOpenAsync(keyId, sessionId, settings.MaxSessionsPerKey, settings.SessionSlotLifetime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // E.g. a Redis ACL from before live audio: count nothing rather than refuse every session.
            LogRegistryFailed(logger, ex, sessionId);
            return true;
        }
    }

    /// <summary>Frees the session's slot. A registry that is unavailable is logged; the slot then expires.</summary>
    internal async Task CloseSlotAsync(Guid keyId, string sessionId)
    {
        try
        {
            await registry.CloseAsync(keyId, sessionId, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRegistryFailed(logger, ex, sessionId);
        }
    }

    /// <summary>A session of <paramref name="key"/> with <paramref name="deployment"/>, whose provider has accepted it.</summary>
    internal RealtimeSession Create(RequestState state, VirtualKey key, CatalogSnapshot snapshot, ModelDeployment deployment, SessionReservation reservation, RealtimeOptions settings)
    {
        var price = deployment.PriceAt(time.GetUtcNow());
        var budget = new SessionBudget(budgets, reservation, price, deployment.ProviderAccount!.Residency, settings, state.RequestId, logger);
        return new RealtimeSession(state, key, deployment, price, RealtimeEventPolicy.For(state, key, snapshot, deployment), budget, settings, time);
    }

    /// <summary>
    /// Relays the session until either side closes it or a check stops it. Whatever happens, the budget blocks it reserved on the
    /// way are released and what its rules found is noted for the usage record.
    /// </summary>
    internal async Task<RealtimeEndReason> RunAsync(RealtimeSession session, WebSocket client, WebSocket upstream, CancellationToken ct)
    {
        var endpoint = session.State.Endpoint;
        metrics.SessionOpened(endpoint);
        try
        {
            using var relay = new RealtimeRelay(client, upstream, session.Policy, session.Meter, session.Settings.MaxMessageBytes, logger, session.IsVllm);
            return await relay.RunAsync(TimeSpan.FromSeconds(session.Settings.BudgetCheckSeconds), token => CheckAsync(session, token), lifetime.ApplicationStopping, ct);
        }
        finally
        {
            metrics.SessionClosed(endpoint);
            await accounting.ReleaseAsync(session.Budget.Extra, session.State.RequestId);
            session.State.PiiAction = session.Policy.PiiApplied;
            session.State.PiiCategories = session.Policy.PiiCategories;
            session.State.PiiHints = session.Policy.PiiHints;
        }
    }

    private async Task<RealtimeStop?> CheckAsync(RealtimeSession session, CancellationToken ct)
    {
        try
        {
            await registry.RenewAsync(session.Key.Id, session.State.RequestId, session.Settings.SessionSlotLifetime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRegistryFailed(logger, ex, session.State.RequestId);
        }

        return await session.CheckAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Realtime session registry unavailable for {RequestId}; the per-key session limit is not enforced")]
    private static partial void LogRegistryFailed(ILogger logger, Exception ex, string requestId);
}

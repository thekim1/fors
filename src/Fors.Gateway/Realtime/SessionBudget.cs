using System.Net.WebSockets;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Budgets;
using Fors.Gateway.Requests;

namespace Fors.Gateway.Realtime;

/// <summary>What was reserved at connect: the reservation, the budgets it was made against and its amount.</summary>
internal sealed record SessionReservation(BudgetReservation First, IReadOnlyList<Budget> Budgets, decimal Usd);

/// <summary>
/// The budget of a running session. A block of minutes was reserved at connect; another is reserved whenever the cost comes
/// close to what is reserved. The extra blocks are released when the session ends, and the first is reconciled to its cost.
/// </summary>
internal sealed class SessionBudget(BudgetService budgets, SessionReservation reservation, ModelPrice? price, DataResidency residency, RealtimeOptions settings, string sessionId, ILogger logger)
{
    private readonly decimal _blockUsd = CostCalculator.Calculate(Block(settings), price);
    private readonly decimal _intervalUsd = CostCalculator.Calculate(CostCalculator.EstimateRealtime(settings.BudgetCheckSeconds), price);
    private decimal _reservedUsd = reservation.Usd;

    /// <summary>The blocks reserved while the session ran.</summary>
    public List<BudgetReservation> Extra { get; } = [];

    /// <summary>The usage a block is reserved for.</summary>
    public static TokenUsage Block(RealtimeOptions settings) => CostCalculator.EstimateRealtime(settings.ReserveMinutes * 60m);

    /// <summary>Reserves another block when the session may cost more than is reserved before the next check. A stop when a budget has no room for it.</summary>
    public async Task<RealtimeStop?> TopUpAsync(decimal costUsd, CancellationToken ct)
    {
        if (reservation.First.Checks.Count == 0 || costUsd + _intervalUsd <= _reservedUsd)
        {
            return null;
        }

        try
        {
            var more = await budgets.ReserveAsync(reservation.Budgets, _blockUsd, 0, [residency], ct);
            if (!more.Allowed)
            {
                return new RealtimeStop(RealtimeEndReason.BudgetExceeded,
                    GatewayError.BudgetExceeded(more.Exceeded!.Budget, "The session is ending."), WebSocketCloseStatus.PolicyViolation);
            }

            Extra.Add(more);
            _reservedUsd += _blockUsd;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The shared store is briefly unavailable: keep the session and try again at the next check.
            RequestAccounting.LogAccountingFailed(logger, ex, sessionId);
        }

        return null;
    }
}

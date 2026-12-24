using System.Globalization;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Requests;

/// <summary>
/// Whether a request may be made now: the key's rate limits and the budgets. A refused request is answered and accounted. While Redis is down
/// every request is refused (503) at once, since nothing can be checked.
/// </summary>
public sealed class RequestAdmission(IRateLimiter rateLimiter, IAdmissionStore admission, BudgetService budgets, ISharedStoreHealth stores, RequestRefusals refusals)
{
    /// <summary>
    /// Counts the request against the key's per-minute limits and, with <paramref name="inFlight"/>, takes one of the
    /// key's in-flight slots until the response has completed (or the client went away). When refused, the 429 has been written.
    /// </summary>
    internal async Task<bool> AcquireRateLimitAsync(HttpContext http, RequestState state, VirtualKey key, CancellationToken ct, bool inFlight = true)
    {
        if (stores.IsDown)
        {
            await refusals.RejectOutageAsync(http, state);
            return false;
        }

        var request = RateLimitFor(key, inFlight);
        var rate = await rateLimiter.AcquireAsync(request.KeyId, request.RequestsPerMinute, request.TokensPerMinute, request.MaxConcurrent, request.LeaseId, ct);
        return await ApplyRateLimitAsync(http, state, key, request, rate);
    }

    /// <summary>
    /// The rate limit and the budget reservation in one round trip (<see cref="IAdmissionStore"/>): the reservation is
    /// made only when the rate limit admits the request. Answers as <see cref="AcquireRateLimitAsync"/> and then
    /// <see cref="TryReserveAsync"/> would; false when refused (the 429 or 402 has been written).
    /// </summary>
    internal async Task<bool> AdmitAsync(HttpContext http, RequestState state, VirtualKey key, IReadOnlyList<Budget> applicable, decimal estimateUsd,
        long estimateTokens, IReadOnlyCollection<DataResidency>? residencies, CancellationToken ct)
    {
        if (budgets.Prepare(applicable, estimateUsd, estimateTokens, residencies) is not { } budget)
        {
            // No budget applies to these targets (token quotas of another residency): only the rate limit is left.
            if (!await AcquireRateLimitAsync(http, state, key, ct))
            {
                return false;
            }

            state.Reservation = BudgetReservation.None;
            return true;
        }

        if (stores.IsDown)
        {
            await refusals.RejectOutageAsync(http, state);
            return false;
        }

        var request = RateLimitFor(key, inFlight: true);
        var admitted = await admission.AdmitAsync(request, budget.Counters, budget.Amounts, ct);
        if (!await ApplyRateLimitAsync(http, state, key, request, admitted.Rate))
        {
            return false;
        }

        return await ApplyReservationAsync(http, state, await budgets.CompleteAsync(budget, admitted.Spend!, ct)) is not null;
    }

    private static RateLimitRequest RateLimitFor(VirtualKey key, bool inFlight)
    {
        var maxConcurrent = inFlight ? key.MaxConcurrentRequests : null;
        // Not the request id: a client may set that, and repeating it would share one slot.
        var lease = maxConcurrent is > 0 ? Guid.NewGuid().ToString("N") : null;
        return new RateLimitRequest(key.Id, key.RequestsPerMinute, key.TokensPerMinute, maxConcurrent, lease);
    }

    /// <summary>Whether the key has a rate limit to check (otherwise no store is asked).</summary>
    internal static bool HasRateLimit(VirtualKey key) =>
        key.RequestsPerMinute is > 0 || key.TokensPerMinute is > 0 || key.MaxConcurrentRequests is > 0;

    private async Task<bool> ApplyRateLimitAsync(HttpContext http, RequestState state, VirtualKey key, RateLimitRequest request, RateLimitDecision rate)
    {
        if (rate.Allowed && request.LeaseId is { } lease)
        {
            var (limiter, keyId) = (rateLimiter, key.Id);
            http.Response.OnCompleted(() =>
            {
                limiter.Release(keyId, lease);
                return Task.CompletedTask;
            });
        }

        if (rate.RequestLimit is { } limit)
        {
            http.Response.Headers[GatewayHeaders.RateLimitLimitRequests] = limit.ToString(CultureInfo.InvariantCulture);
            http.Response.Headers[GatewayHeaders.RateLimitRemainingRequests] = Math.Max(0, rate.RequestsRemaining ?? 0).ToString(CultureInfo.InvariantCulture);
        }

        if (rate.Allowed)
        {
            return true;
        }

        var retryAfter = Math.Max(1, (int)Math.Ceiling(rate.RetryAfter.TotalSeconds));
        http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        await refusals.RejectAsync(http, state, rate.Reason == "concurrency"
            ? GatewayError.TooManyConcurrentRequests(key.MaxConcurrentRequests ?? 0)
            : GatewayError.RateLimited(rate.Reason == "tokens", retryAfter), RequestOutcome.RateLimited);
        return false;
    }

    /// <summary>
    /// Reserves <paramref name="estimateUsd"/> against every applicable cost budget and <paramref name="estimateTokens"/>
    /// against the token budgets that count one of <paramref name="residencies"/>, and reports what remains in
    /// <c>x-fors-budget-remaining-usd</c>. Null when a budget is exhausted (the 402 has been written).
    /// </summary>
    internal async Task<BudgetReservation?> TryReserveAsync(HttpContext http, RequestState state, IReadOnlyList<Budget> applicable,
        decimal estimateUsd, CancellationToken ct, long estimateTokens = 0, IReadOnlyCollection<DataResidency>? residencies = null)
    {
        return await ApplyReservationAsync(http, state, await budgets.ReserveAsync(applicable, estimateUsd, estimateTokens, residencies, ct));
    }

    private async Task<BudgetReservation?> ApplyReservationAsync(HttpContext http, RequestState state, BudgetReservation reservation)
    {
        state.Reservation = reservation;
        if (reservation.RemainingUsd is { } remainingBefore)
        {
            ResponseHeaders.SetBudgetRemaining(http, remainingBefore);
        }

        if (reservation.Allowed)
        {
            return reservation;
        }

        await refusals.RejectAsync(http, state, GatewayError.BudgetExceeded(reservation.Exceeded!.Budget, "Contact the budget owner."), RequestOutcome.BudgetExceeded);
        return null;
    }
}

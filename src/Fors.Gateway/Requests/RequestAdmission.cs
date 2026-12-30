using System.Collections.Concurrent;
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
public sealed class RequestAdmission(IRateLimiter rateLimiter, IAdmissionStore admission, BudgetService budgets, ISharedStoreHealth stores, RequestRefusals refusals, TimeProvider time)
{
    /// <summary>Per-minute refusals still in force, by key: until then the store would refuse the key again.</summary>
    private readonly ConcurrentDictionary<Guid, Refusal> _refused = new();

    /// <summary>Requests in progress in this instance, for keys that have a limit on them.</summary>
    private readonly ConcurrentDictionary<Guid, int> _inProgress = new();

    /// <summary>A refusal of the per-minute limits as they were (an admin may have raised them since).</summary>
    private sealed record Refusal(DateTimeOffset Until, bool Tokens, int? RequestsPerMinute, int? TokensPerMinute);

    /// <summary>
    /// Refuses, before the body is read, a key that this instance knows is at its limit: the store refused it and the time to wait has
    /// not passed, or this instance alone has as many of its requests in progress as it may. True when refused (the 429 has been
    /// written). Asks no store, so a key that is let through here can still be refused by <see cref="AcquireRateLimitAsync"/>.
    /// </summary>
    internal async Task<bool> RefuseEarlyAsync(HttpContext http, RequestState state, VirtualKey key)
    {
        if (key.MaxConcurrentRequests is > 0 and var max && _inProgress.GetValueOrDefault(key.Id) >= max)
        {
            await RefuseAsync(http, state, key, new RateLimitDecision(false, key.RequestsPerMinute, null, TimeSpan.FromSeconds(1), Concurrency));
            return true;
        }

        if (!_refused.TryGetValue(key.Id, out var refusal))
        {
            return false;
        }

        var left = refusal.Until - time.GetUtcNow();
        if (left <= TimeSpan.Zero || refusal.RequestsPerMinute != key.RequestsPerMinute || refusal.TokensPerMinute != key.TokensPerMinute)
        {
            _refused.TryRemove(KeyValuePair.Create(key.Id, refusal));
            return false;
        }

        await RefuseAsync(http, state, key, new RateLimitDecision(false, key.RequestsPerMinute, 0, left, refusal.Tokens ? Tokens : "requests"));
        return true;
    }

    /// <summary>Counts the request as in progress in this instance until it is disposed of; null for a key without a limit on them.</summary>
    internal IDisposable? Enter(VirtualKey key)
    {
        if (key.MaxConcurrentRequests is not > 0)
        {
            return null;
        }

        _inProgress.AddOrUpdate(key.Id, 1, static (_, n) => n + 1);
        return new InProgress(_inProgress, key.Id);
    }

    /// <summary>Requests of a key with a limit on them that are in progress in this instance (tests).</summary>
    internal int InProgressOf(Guid keyId) => _inProgress.GetValueOrDefault(keyId);

    private sealed class InProgress(ConcurrentDictionary<Guid, int> counts, Guid keyId) : IDisposable
    {
        public void Dispose()
        {
            if (counts.AddOrUpdate(keyId, 0, static (_, n) => n - 1) == 0)
            {
                counts.TryRemove(KeyValuePair.Create(keyId, 0)); // only if none has come since
            }
        }
    }

    private const string Concurrency = "concurrency", Tokens = "tokens";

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
        // The slot's own id; only the release uses it.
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

        if (rate.Allowed)
        {
            SetLimitHeaders(http, rate);
            return true;
        }

        // The store's answer is in whole seconds, rounded up: without the last one it cannot say yes before this ends.
        if (rate.Reason != Concurrency && rate.RetryAfter > TimeSpan.FromSeconds(1))
        {
            _refused[key.Id] = new Refusal(time.GetUtcNow() + rate.RetryAfter - TimeSpan.FromSeconds(1), rate.Reason == Tokens, key.RequestsPerMinute, key.TokensPerMinute);
        }

        await RefuseAsync(http, state, key, rate);
        return false;
    }

    private static void SetLimitHeaders(HttpContext http, RateLimitDecision rate)
    {
        if (rate.RequestLimit is { } limit)
        {
            http.Response.Headers[GatewayHeaders.RateLimitLimitRequests] = limit.ToString(CultureInfo.InvariantCulture);
            http.Response.Headers[GatewayHeaders.RateLimitRemainingRequests] = Math.Max(0, rate.RequestsRemaining ?? 0).ToString(CultureInfo.InvariantCulture);
        }
    }

    private async Task RefuseAsync(HttpContext http, RequestState state, VirtualKey key, RateLimitDecision rate)
    {
        SetLimitHeaders(http, rate);
        var retryAfter = Math.Max(1, (int)Math.Ceiling(rate.RetryAfter.TotalSeconds));
        http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        await refusals.RejectAsync(http, state, rate.Reason == Concurrency
            ? GatewayError.TooManyConcurrentRequests(key.MaxConcurrentRequests ?? 0)
            : GatewayError.RateLimited(rate.Reason == Tokens, retryAfter), RequestOutcome.RateLimited);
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

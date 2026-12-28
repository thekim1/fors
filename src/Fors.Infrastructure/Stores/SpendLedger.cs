using StackExchange.Redis;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Stores;

/// <summary>
/// A spend counter for one budget and period window, with its limit: micro-USD (1 USD = 1 000 000) for cost budgets,
/// tokens for token budgets.
/// </summary>
public sealed record SpendCounter(string Key, long Limit, TimeSpan TimeToLive)
{
    public static string KeyFor(BudgetScope scope, Guid scopeId, BudgetPeriod period, DateTimeOffset periodStart) =>
        RedisKeys.Spend(scope, scopeId, period, periodStart);

    /// <summary>The counter of a budget: cost budgets by owner and period, token budgets also by the residency they count.</summary>
    public static string KeyFor(Budget budget, DateTimeOffset periodStart)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return budget.Unit == BudgetUnit.Tokens
            ? RedisKeys.TokenSpend(budget.Scope, budget.ScopeId, budget.Period, periodStart, budget.Residency)
            : RedisKeys.Spend(budget.Scope, budget.ScopeId, budget.Period, periodStart);
    }
}

/// <summary>
/// Outcome of <see cref="ISpendLedger.ReserveAsync"/>. <c>ExhaustedIndex</c> is -1 when the amount was reserved.
/// <c>ValuesBefore</c> holds every counter's value before this reservation (empty when counters are missing).
/// </summary>
public sealed record SpendReservation(int ExhaustedIndex, IReadOnlyList<long> ValuesBefore, IReadOnlyList<int> Missing)
{
    public bool Reserved => ExhaustedIndex < 0 && Missing.Count == 0;
}

/// <summary>
/// Shared spend counters used for budget enforcement. Counters include in-flight reservations;
/// reservations are reconciled to actual cost after the provider call. The Redis implementation is bounded by the
/// multiplexer's timeouts rather than the cancellation token.
/// </summary>
public interface ISpendLedger
{
    /// <summary>Returns the current value per key, or null if the key is missing (needs seeding from Postgres).</summary>
    Task<IReadOnlyList<long?>> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken);

    /// <summary>Seeds a missing counter. No-op if it already exists (another instance won the race).</summary>
    Task InitializeAsync(string key, long valueMicroUsd, TimeSpan timeToLive, CancellationToken cancellationToken);

    /// <summary>Removes counters, so that the next reservation has them seeded from Postgres.</summary>
    Task ForgetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically, in one round trip, checks every counter is below its limit with room for its amount (one per counter:
    /// micro-USD or tokens) and adds it, and returns each counter's value before the reservation. Unless
    /// <paramref name="missingAsZero"/> is set, nothing is reserved when a counter is missing: the result lists the
    /// missing counters so the caller can seed them and try again.
    /// </summary>
    Task<SpendReservation> ReserveAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces what was reserved in each counter (at least 1) with what was used, and returns the new values: what has been
    /// spent, plus what other running requests have reserved. Null for a counter that was lost after the reservation (Redis
    /// was emptied): it is left missing, so that the next reservation has it seeded.
    /// </summary>
    Task<IReadOnlyList<long?>> ReconcileAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> reserved, IReadOnlyList<long> used, CancellationToken cancellationToken);
}

public static class SpendLedgerExtensions
{
    /// <summary>The same amount reserved against every counter.</summary>
    public static Task<SpendReservation> ReserveAsync(this ISpendLedger ledger, IReadOnlyList<SpendCounter> counters, long amount, bool missingAsZero,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(counters);
        return ledger.ReserveAsync(counters, [.. Enumerable.Repeat(amount, counters.Count)], missingAsZero, cancellationToken);
    }
}

public sealed class InMemorySpendLedger : ISpendLedger
{
    private readonly Dictionary<string, long> _values = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public Task<IReadOnlyList<long?>> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<long?> result = [.. keys.Select(k => _values.TryGetValue(k, out var v) ? v : (long?)null)];
            return Task.FromResult(result);
        }
    }

    public Task InitializeAsync(string key, long valueMicroUsd, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _values.TryAdd(key, valueMicroUsd);
        }

        return Task.CompletedTask;
    }

    public Task ForgetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var key in keys)
            {
                _values.Remove(key);
            }
        }

        return Task.CompletedTask;
    }

    public Task<SpendReservation> ReserveAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            List<int> missing = missingAsZero ? [] : [.. counters.Select((c, i) => (c, i)).Where(x => !_values.ContainsKey(x.c.Key)).Select(x => x.i)];
            if (missing.Count > 0)
            {
                return Task.FromResult(new SpendReservation(-1, [], missing));
            }

            var before = counters.Select(c => _values.GetValueOrDefault(c.Key)).ToArray();
            for (var i = 0; i < counters.Count; i++)
            {
                if (before[i] >= counters[i].Limit || amounts[i] > counters[i].Limit - before[i])
                {
                    return Task.FromResult(new SpendReservation(i, before, []));
                }
            }

            for (var i = 0; i < counters.Count; i++)
            {
                _values[counters[i].Key] = before[i] + amounts[i];
            }

            return Task.FromResult(new SpendReservation(-1, before, []));
        }
    }

    public Task<IReadOnlyList<long?>> ReconcileAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> reserved, IReadOnlyList<long> used, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var result = new long?[counters.Count];
            for (var i = 0; i < counters.Count; i++)
            {
                var value = _values.GetValueOrDefault(counters[i].Key) + used[i] - reserved[i];
                if (value < used[i])
                {
                    _values.Remove(counters[i].Key);
                }
                else
                {
                    result[i] = _values[counters[i].Key] = value;
                }
            }

            return Task.FromResult<IReadOnlyList<long?>>(result);
        }
    }
}

public sealed class RedisSpendLedger(IConnectionMultiplexer redis) : ISpendLedger
{
    // reserve(ko, ao, v, vo) takes the counters from KEYS[ko + 1] on, their values from v[vo + 1] on and its arguments from
    // ARGV[ao + 1] on: missing-as-zero, then per counter: amount, limit, TTL (s). Returns {-2, missing indexes} | {exhausted
    // index, values before} | {-1, values before}. A function with offsets, so the admission script (RedisAdmissionStore) can
    // run it after the rate limit's keys and arguments. Only a counter it creates gets its TTL here: the others have one
    // from InitializeAsync, and it always ends at the same time (a day after the budget period).
    internal const string ReserveFunction = """
        local function reserve(ko, ao, v, vo)
          local values, missing, count = {}, {}, #KEYS - ko
          for i = 1, count do
            local value = v[vo + i]
            if value then
              values[i] = tonumber(value)
            elseif ARGV[ao + 1] == '1' then
              values[i] = 0
            else
              missing[#missing + 1] = i - 1
            end
          end
          if #missing > 0 then return {-2, missing} end
          for i = 1, count do
            local amount = tonumber(ARGV[ao + i * 3 - 1])
            local limit = tonumber(ARGV[ao + i * 3])
            if values[i] >= limit or amount > limit - values[i] then return {i - 1, values} end
          end
          for i = 1, count do
            redis.call('INCRBY', KEYS[ko + i], ARGV[ao + i * 3 - 1])
            if not v[vo + i] then redis.call('EXPIRE', KEYS[ko + i], ARGV[ao + i * 3 + 1]) end
          end
          return {-1, values}
        end

        """;

    private const string ReserveScript = ReserveFunction + "return reserve(0, 0, redis.call('MGET', unpack(KEYS)), 0)";

    public async Task<IReadOnlyList<long?>> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return [];
        }

        var values = await redis.GetDatabase().StringGetAsync([.. keys.Select(k => (RedisKey)k)]).AnsweredAsync();
        return [.. values.Select(v => v.HasValue ? (long?)(long)v : null)];
    }

    public Task InitializeAsync(string key, long valueMicroUsd, TimeSpan timeToLive, CancellationToken cancellationToken) =>
        redis.GetDatabase().StringSetAsync(key, valueMicroUsd, timeToLive, When.NotExists).AnsweredAsync();

    public Task ForgetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken) =>
        keys.Count == 0 ? Task.CompletedTask : redis.GetDatabase().DeleteKeysAsync([.. keys.Select(k => (RedisKey)k)]);

    public async Task<SpendReservation> ReserveAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero, CancellationToken cancellationToken)
    {
        if (counters.Count == 0)
        {
            return new SpendReservation(-1, [], []);
        }

        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(ReserveScript, CounterKeys(counters), ReserveArgs(counters, amounts, missingAsZero)).AnsweredAsync())!;
        return Reservation(result);
    }

    internal static RedisKey[] CounterKeys(IReadOnlyList<SpendCounter> counters) => [.. counters.Select(c => (RedisKey)c.Key)];

    /// <summary>The arguments of <see cref="ReserveFunction"/>.</summary>
    internal static RedisValue[] ReserveArgs(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> amounts, bool missingAsZero)
    {
        var args = new RedisValue[1 + (counters.Count * 3)];
        args[0] = missingAsZero ? 1 : 0;
        for (var i = 0; i < counters.Count; i++)
        {
            args[1 + (i * 3)] = amounts[i];
            args[2 + (i * 3)] = counters[i].Limit;
            args[3 + (i * 3)] = (long)Expiry(counters[i]).TotalSeconds;
        }

        return args;
    }

    /// <summary>The reservation from <c>reserve()</c>'s result.</summary>
    internal static SpendReservation Reservation(RedisResult[] result)
    {
        var status = (int)result[0];
        var items = (RedisResult[])result[1]!;
        return status == -2
            ? new SpendReservation(-1, [], [.. items.Select(r => (int)r)])
            : new SpendReservation(status, [.. items.Select(r => (long)r)], []);
    }

    public async Task<IReadOnlyList<long?>> ReconcileAsync(IReadOnlyList<SpendCounter> counters, IReadOnlyList<long> reserved, IReadOnlyList<long> used, CancellationToken cancellationToken)
    {
        // Issued together so they are pipelined: one round trip however many budgets apply.
        var db = redis.GetDatabase();
        var values = await Task.WhenAll(counters.Select((c, i) => db.StringIncrementAsync(c.Key, used[i] - reserved[i]))).AnsweredAsync();
        var result = new long?[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            // The reservation was in the counter, so at least what was used is left. Less means that the counter was lost while the
            // request ran (Redis was emptied) and INCRBY made a new one that knows nothing of what was spent before. Kept, it would
            // start the budget over for the rest of its period.
            if (values[i] < used[i])
            {
                _ = db.DeleteKeysAsync([counters[i].Key], CommandFlags.FireAndForget);
            }
            else
            {
                result[i] = values[i];
            }
        }

        return result;
    }

    private static TimeSpan Expiry(SpendCounter counter) => TimeSpan.FromSeconds(Math.Max(60, Math.Floor(counter.TimeToLive.TotalSeconds)));
}

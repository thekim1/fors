using Microsoft.Extensions.DependencyInjection;
using Fors.Infrastructure.Stores;
using StackExchange.Redis;

namespace Fors.IntegrationTests;

/// <summary>
/// The admission scripts decide who is let through. The in-memory stores follow the same rules in plain C#, so they say what the
/// scripts must answer. Runs with the rights of the production Redis ACL, like the gateway.
/// </summary>
public sealed class RedisAdmissionTests(IntegrationFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IConnectionMultiplexer Redis => fixture.GatewayServices.GetRequiredService<IConnectionMultiplexer>();

    /// <summary>
    /// Random requests, answers and pauses with small limits, so that every kind of refusal happens: requests, tokens, in flight,
    /// a full budget, a missing counter. Each step must give the same answer from both, and leave the same counters.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task The_scripts_answer_like_the_in_memory_stores(int seed)
    {
#pragma warning disable CA5394 // Not for security: a fixed seed, so a failure can be repeated.
        var random = new Random(seed);
        // The limits look at calendar minutes, so the start time decides the outcomes as much as the seed does.
        var time = new SteppedTime(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
        var (limiter, ledger) = (new RedisRateLimiter(Redis, time), new RedisSpendLedger(Redis));
        var redis = new RedisAdmissionStore(Redis, limiter, ledger, time);
        var (expectedLimiter, expectedLedger) = (new InMemoryRateLimiter(time), new InMemorySpendLedger());
        var memory = new SequentialAdmissionStore(expectedLimiter, expectedLedger);
        var prefix = $"fors:integration:{Guid.NewGuid():N}:";
        var outcomes = new Dictionary<string, int>();
        var lost = 0;

        for (var round = 0; round < 12; round++)
        {
            var key = Guid.NewGuid();
            SpendCounter[] counters = [.. Enumerable.Range(0, random.Next(0, 4))
                .Select(i => new SpendCounter($"{prefix}{round}:{i}", random.Next(100, 1500), TimeSpan.FromMinutes(5)))];
            int? requests = random.Next(4) == 0 ? null : random.Next(3, 12);
            int? tokens = random.Next(2) == 0 ? null : random.Next(200, 800);
            int? inFlight = random.Next(2) == 0 ? null : random.Next(1, 4);
            var leases = new Queue<string>();
            for (var step = 0; step < 40; step++)
            {
                var lease = Guid.NewGuid().ToString("N");
                var rate = new RateLimitRequest(key, requests, tokens, inFlight, lease);
                long[] amounts = [.. counters.Select(_ => (long)random.Next(0, 200))];
                var actual = await redis.AdmitAsync(rate, counters, amounts, Ct);
                var expected = await memory.AdmitAsync(rate, counters, amounts, Ct);

                var where = $"seed {seed}, round {round}, step {step}";
                actual.Rate.ShouldBe(expected.Rate, where);
                (actual.Spend is null).ShouldBe(expected.Spend is null, where);
                if (actual.Spend is { } spend)
                {
                    spend.ExhaustedIndex.ShouldBe(expected.Spend!.ExhaustedIndex, where);
                    spend.ValuesBefore.ShouldBe(expected.Spend.ValuesBefore, where);
                    spend.Missing.ShouldBe(expected.Spend.Missing, where);
                }

                var outcome = actual.Rate.Reason ?? (actual.Spend is { Missing.Count: > 0 } ? "missing" : actual.Spend is { ExhaustedIndex: >= 0 } ? "budget" : "admitted");
                outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
                if (outcome == "missing")
                {
                    // As the gateway does: seed the counters, or (every other time) count them from zero.
                    if (random.Next(2) == 0)
                    {
                        foreach (var i in actual.Spend!.Missing)
                        {
                            var value = random.Next(0, 300);
                            await ledger.InitializeAsync(counters[i].Key, value, counters[i].TimeToLive, Ct);
                            await expectedLedger.InitializeAsync(counters[i].Key, value, counters[i].TimeToLive, Ct);
                        }
                    }
                    else
                    {
                        var fromZero = await ledger.ReserveAsync(counters, amounts, missingAsZero: true, Ct);
                        var expectedFromZero = await expectedLedger.ReserveAsync(counters, amounts, missingAsZero: true, Ct);
                        fromZero.ExhaustedIndex.ShouldBe(expectedFromZero.ExhaustedIndex, where);
                        fromZero.ValuesBefore.ShouldBe(expectedFromZero.ValuesBefore, where);
                    }
                }

                if (actual.Rate.Allowed && inFlight is not null)
                {
                    leases.Enqueue(lease);
                }

                if (leases.Count > 0 && random.Next(3) == 0)
                {
                    var done = leases.Dequeue();
                    limiter.Release(key, done);
                    expectedLimiter.Release(key, done);
                }

                if (random.Next(2) == 0)
                {
                    var used = random.Next(1, 120);
                    await limiter.RecordTokensAsync(key, used, Ct);
                    await expectedLimiter.RecordTokensAsync(key, used, Ct);
                    // Not always the amount that was reserved, so now and then a counter looks lost and is taken away.
                    long[] reserved = [.. counters.Select(_ => (long)random.Next(1, 120))];
                    long[] spent = [.. counters.Select(_ => (long)random.Next(0, 80))];
                    var left = await ledger.ReconcileAsync(counters, reserved, spent, Ct);
                    left.ShouldBe(await expectedLedger.ReconcileAsync(counters, reserved, spent, Ct), where);
                    lost += left.Count(value => value is null);
                }

                time.Advance(TimeSpan.FromMilliseconds(random.Next(8) == 0 ? random.Next(20_000, 70_000) : random.Next(0, 3000)));
            }

            string[] keys = [.. counters.Select(c => c.Key)];
            (await ledger.GetAsync(keys, Ct)).ShouldBe(await expectedLedger.GetAsync(keys, Ct), $"seed {seed}, round {round}");
        }
#pragma warning restore CA5394

        // Every kind of answer was compared, not only the common one.
        string.Join(' ', outcomes.Keys.Order(StringComparer.Ordinal)).ShouldBe("admitted budget concurrency missing requests tokens", $"seed {seed}");
        lost.ShouldBePositive($"seed {seed}");
    }

    /// <summary>A counter without an expiry would stay in Redis forever, so each way to create one must set it.</summary>
    [Fact]
    public async Task Every_new_counter_expires()
    {
        var ledger = new RedisSpendLedger(Redis);
        var limiter = new RedisRateLimiter(Redis, TimeProvider.System);
        var admission = new RedisAdmissionStore(Redis, limiter, ledger, TimeProvider.System);

        var reserved = Counter();
        (await ledger.ReserveAsync([reserved], 5, missingAsZero: true, Ct)).Reserved.ShouldBeTrue();
        (await HasExpiryAsync(reserved.Key)).ShouldBeTrue("reserved from zero");

        var seeded = Counter();
        await ledger.InitializeAsync(seeded.Key, 0, seeded.TimeToLive, Ct);
        var key = Guid.NewGuid();
        var minute = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
        (await admission.AdmitAsync(new RateLimitRequest(key, 10, null, 2, "lease"), [seeded], [5], Ct)).Spend!.Reserved.ShouldBeTrue();
        (await HasExpiryAsync(seeded.Key)).ShouldBeTrue("seeded, then reserved");
        (await HasExpiryAsync($"fors:inflight:{key:N}")).ShouldBeTrue("in flight");
        // The clock may have passed into the next minute, or stepped back, since the minute was read.
        var requests = new[] { minute - 1, minute, minute + 1 }.Select(m => $"fors:rl:req:{key:N}:{m}").ToArray();
        var values = await Redis.GetDatabase().StringGetAsync([.. requests.Select(r => (RedisKey)r)]);
        (await HasExpiryAsync(requests[Array.FindIndex(values, v => v.HasValue)])).ShouldBeTrue("requests this minute");
    }

    /// <summary>
    /// Redis keeps nothing on disk, so a restart empties it. The actual cost of a request that was running must not make the counter anew:
    /// the budget would start over for the rest of its period.
    /// </summary>
    [Fact]
    public async Task A_counter_lost_while_a_request_runs_is_left_to_be_seeded()
    {
        var ledger = new RedisSpendLedger(Redis);
        var (lost, kept) = (Counter(), Counter());
        foreach (var counter in new[] { lost, kept })
        {
            await ledger.InitializeAsync(counter.Key, 900, counter.TimeToLive, Ct);
        }

        (await ledger.ReserveAsync([lost, kept], 50, missingAsZero: false, Ct)).Reserved.ShouldBeTrue();
        await Redis.GetDatabase().ExecuteAsync("DEL", lost.Key); // the ACL does not allow UNLINK, which KeyDeleteAsync sends
        (await ledger.ReconcileAsync([lost, kept], [50, 50], [20, 20], Ct)).ShouldBe([null, 920L]);

        (await ledger.ReserveAsync([lost, kept], 50, missingAsZero: false, Ct)).Missing.ShouldBe([0]);
        await ledger.InitializeAsync(lost.Key, 920, lost.TimeToLive, Ct);
        (await ledger.ReserveAsync([lost, kept], 100, missingAsZero: false, Ct)).ExhaustedIndex.ShouldBe(0); // the limit holds: 1000
    }

    private static SpendCounter Counter() => new($"fors:integration:{Guid.NewGuid():N}", 1000, TimeSpan.FromMinutes(5));

    /// <summary>The ACL does not allow TTL, but EXPIRE … NX answers the same question: it only succeeds on a key without an expiry.</summary>
    private async Task<bool> HasExpiryAsync(string key)
    {
        var db = Redis.GetDatabase();
        var exists = key.StartsWith("fors:inflight:", StringComparison.Ordinal) ? await db.SortedSetLengthAsync(key) > 0 : (await db.StringGetAsync(key)).HasValue;
        exists.ShouldBeTrue(key + " exists"); // a missing key also refuses the expiry
        return !await db.KeyExpireAsync(key, TimeSpan.FromMinutes(1), ExpireWhen.HasNoExpiry);
    }

    private sealed class SteppedTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}

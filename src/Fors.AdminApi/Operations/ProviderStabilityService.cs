using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Fors.Domain;
using Fors.Domain.Budgets;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Operations;

/// <summary>What the admin UI shows for a provider (computed here so the UI never re-implements the thresholds).</summary>
public enum ProviderStatus
{
    Healthy,
    Degraded,
    Unhealthy,
    CircuitOpen,
    NoRecentTraffic,
    Disabled,
}

/// <summary>The width of a time-series bucket in <c>/api/ops/providers/stats</c> (case-insensitive).</summary>
public enum StatsBucket
{
    Hour,
    Day,
}

/// <summary>The requests sent to a provider in a period, aggregated in the database; attempts a fallback followed are included.</summary>
public sealed class ProviderUsageStats
{
    public Guid ProviderId { get; set; }
    public string? ProviderName { get; set; }
    public long Requests { get; set; }

    /// <summary>
    /// The usage records of <see cref="Requests"/>: requests this provider answered or was the last to fail. The rest are
    /// failed attempts that another attempt followed.
    /// </summary>
    public long Recorded { get; set; }

    /// <summary>Every request that did not succeed (client errors and cancellations included).</summary>
    public long Errors { get; set; }

    /// <summary>Failures the provider is responsible for; see <see cref="ProviderStabilityService"/>.</summary>
    public long ProviderErrors { get; set; }

    public long Fallbacks { get; set; }
    public int? P50FirstTokenMs { get; set; }
    public int? P95FirstTokenMs { get; set; }
    public long RecentRequests { get; set; }
    public long RecentProviderErrors { get; set; }
}

/// <summary>One provider's figures in one time bucket.</summary>
public sealed class ProviderBucketStats
{
    public Guid ProviderId { get; set; }
    public DateTimeOffset BucketStart { get; set; }
    public long Requests { get; set; }
    public long ProviderErrors { get; set; }
    public long Fallbacks { get; set; }
    public int? P50FirstTokenMs { get; set; }
    public int? P95FirstTokenMs { get; set; }
}

/// <summary>Failed attempts at a provider with one cause.</summary>
public sealed class ProviderCauseStats
{
    public Guid ProviderId { get; set; }
    public string? ProviderName { get; set; }
    public required string Cause { get; set; }
    public long Failures { get; set; }

    /// <summary>
    /// Those that another attempt followed (<see cref="Domain.Entities.FailedAttempt.FollowedCount"/>) and count as provider
    /// errors: 0 for rate limits.
    /// </summary>
    public long Followed { get; set; }

    public long RecentFollowed { get; set; }
}

/// <summary>Failed attempts at a provider that another attempt followed, in one time bucket.</summary>
public sealed class ProviderFollowedStats
{
    public Guid ProviderId { get; set; }
    public DateTimeOffset BucketStart { get; set; }
    public long Followed { get; set; }
}

/// <summary>
/// Provider status and stability figures. The gateway writes one usage record per request, attributed to the provider that
/// answered or failed last; the failures before it, which a fallback or a retry followed, are in
/// <see cref="Domain.Entities.FailedAttempt"/>. A provider's requests and provider errors are the sum of both, so each attempt
/// counts once and a provider whose failures are always saved by a fallback does not look healthy. A rate limit that a fallback
/// absorbed is a quota, not a health problem (as for the circuit), and often intended: it is only listed among the causes. Failed attempts are recorded
/// from 0.16.0; for the time before, the figures are those of the usage records alone.
/// <para>
/// Speed is the <b>provider's time to first token</b> (<c>ProviderFirstTokenMs</c>): on streamed answers, from sending the
/// request to the provider that answered until its first event. A request's end-to-end <c>LatencyMs</c> would not do: it
/// grows with the length of the answer and includes failed fallback attempts on other providers and the gateway's own
/// time. Answers that are not streamed only arrive once complete, so they have no comparable figure and are left out.
/// </para>
/// <para>
/// A <b>provider error</b> is a request with outcome <c>ProviderError</c> and a 5xx status: the provider failed, timed out
/// or broke off a stream. Client errors the provider rejected (4xx, outcome <c>ProviderError</c> too), cancellations,
/// rejections by the gateway (budget, rate limit, PII) and the gateway's own internal errors are not held against it.
/// </para>
/// </summary>
public sealed class ProviderStabilityService(GatewayDbContext db)
{
    /// <summary>The recent window the status is computed over.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromHours(1);

    /// <summary>Fewer requests than this in <see cref="RecentWindow"/> are too few to call a provider degraded.</summary>
    public const int MinimumRecentRequests = 10;

    public const double DegradedErrorRate = 0.05;
    public const double UnhealthyErrorRate = 0.5;
    public const int MaxHourBucketDays = 7;
    public const int MaxDayBucketDays = 90;

    /// <summary>Day buckets follow the municipality's calendar; hour buckets are the same in UTC (whole-hour offsets).</summary>
    public static readonly string TimeZone = BudgetPeriods.Stockholm.Id;

    // Written by the gateway's GatewayErrorCodes.InternalError: an exception in the gateway, not the provider's fault.
    private const string InternalErrorCode = "internal_error";
    private static readonly string ProviderError = nameof(RequestOutcome.ProviderError);
    private static readonly string RateLimited = nameof(ProviderFailureCause.RateLimited);
    private static readonly string Success = nameof(RequestOutcome.Success);

    /// <summary>
    /// Requests, errors, provider errors, fallbacks and time-to-first-token percentiles per provider in [<paramref name="from"/>,
    /// <paramref name="to"/>), plus requests and provider errors since <paramref name="recentSince"/>, aggregated in SQL.
    /// Only streamed answers have a time to first token (live audio sessions and answers that were not streamed have
    /// none); <c>percentile_disc</c> skips the others and picks the smallest value at or above the percentile, as the
    /// nearest-rank method does. <c>Causes</c> are all failed attempts by cause, most frequent first.
    /// </summary>
    public async Task<(List<ProviderUsageStats> Providers, ILookup<Guid, ProviderCauseStats> Causes)> PeriodAsync(
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset recentSince, CancellationToken ct)
    {
        var stats = await UsageAsync(from, to, recentSince, ct);
        var causes = await db.Database.SqlQuery<ProviderCauseStats>($"""
            SELECT "ProviderAccountId" AS "ProviderId", max("ProviderName") AS "ProviderName", "Cause",
                   sum("Count") AS "Failures",
                   coalesce(sum("FollowedCount") FILTER (WHERE "Cause" <> {RateLimited}), 0) AS "Followed",
                   coalesce(sum("FollowedCount") FILTER (WHERE "Cause" <> {RateLimited} AND "LastSeen" >= {recentSince}), 0) AS "RecentFollowed"
            FROM "FailedAttempts"
            WHERE "LastSeen" >= {from} AND "LastSeen" < {to}
            GROUP BY "ProviderAccountId", "Cause"
            ORDER BY "Failures" DESC, "Cause"
            """).ToListAsync(ct);
        foreach (var provider in causes.GroupBy(c => c.ProviderId))
        {
            var s = stats.Find(s => s.ProviderId == provider.Key);
            var (followed, recent) = (provider.Sum(c => c.Followed), provider.Sum(c => c.RecentFollowed));
            if (s is null)
            {
                if (followed == 0)
                {
                    continue;
                }

                stats.Add(s = new ProviderUsageStats { ProviderId = provider.Key, ProviderName = provider.First().ProviderName });
            }

            s.Requests += followed;
            s.Errors += followed;
            s.ProviderErrors += followed;
            s.RecentRequests += recent;
            s.RecentProviderErrors += recent;
        }

        return (stats, causes.ToLookup(c => c.ProviderId));
    }

    private Task<List<ProviderUsageStats>> UsageAsync(DateTimeOffset from, DateTimeOffset to, DateTimeOffset recentSince, CancellationToken ct) =>
        db.Database.SqlQuery<ProviderUsageStats>($"""
            SELECT "ProviderAccountId" AS "ProviderId",
                   max("ProviderName") AS "ProviderName",
                   count(*) AS "Requests",
                   count(*) AS "Recorded",
                   count(*) FILTER (WHERE "Outcome" <> {Success}) AS "Errors",
                   count(*) FILTER (WHERE "Outcome" = {ProviderError} AND "StatusCode" >= 500 AND "ErrorCode" IS DISTINCT FROM {InternalErrorCode}) AS "ProviderErrors",
                   count(*) FILTER (WHERE "FallbackCount" > 0) AS "Fallbacks",
                   percentile_disc(0.5) WITHIN GROUP (ORDER BY "ProviderFirstTokenMs") AS "P50FirstTokenMs",
                   percentile_disc(0.95) WITHIN GROUP (ORDER BY "ProviderFirstTokenMs") AS "P95FirstTokenMs",
                   count(*) FILTER (WHERE "Timestamp" >= {recentSince}) AS "RecentRequests",
                   count(*) FILTER (WHERE "Timestamp" >= {recentSince} AND "Outcome" = {ProviderError} AND "StatusCode" >= 500 AND "ErrorCode" IS DISTINCT FROM {InternalErrorCode}) AS "RecentProviderErrors"
            FROM "UsageRecords"
            WHERE "Timestamp" >= {from} AND "Timestamp" < {to} AND "ProviderAccountId" IS NOT NULL
            GROUP BY "ProviderAccountId"
            """).ToListAsync(ct);

    /// <summary>The same figures per provider and bucket (only buckets with traffic), bucketed in SQL.</summary>
    public async Task<List<ProviderBucketStats>> BucketsAsync(DateTimeOffset from, DateTimeOffset to, StatsBucket bucket, CancellationToken ct)
    {
        // date_trunc's field name and the zone are parameters, never spliced into the SQL. Hours are cut in UTC so the
        // autumn DST change does not merge two hours into one bucket; Stockholm's offset is whole hours, so they match.
        var unit = EnumQuery.Name(bucket);
        var zone = bucket == StatsBucket.Hour ? "UTC" : TimeZone;
        var buckets = await db.Database.SqlQuery<ProviderBucketStats>($"""
            SELECT "ProviderAccountId" AS "ProviderId",
                   date_trunc({unit}, "Timestamp" AT TIME ZONE {zone}) AT TIME ZONE {zone} AS "BucketStart",
                   count(*) AS "Requests",
                   count(*) FILTER (WHERE "Outcome" = {ProviderError} AND "StatusCode" >= 500 AND "ErrorCode" IS DISTINCT FROM {InternalErrorCode}) AS "ProviderErrors",
                   count(*) FILTER (WHERE "FallbackCount" > 0) AS "Fallbacks",
                   percentile_disc(0.5) WITHIN GROUP (ORDER BY "ProviderFirstTokenMs") AS "P50FirstTokenMs",
                   percentile_disc(0.95) WITHIN GROUP (ORDER BY "ProviderFirstTokenMs") AS "P95FirstTokenMs"
            FROM "UsageRecords"
            WHERE "Timestamp" >= {from} AND "Timestamp" < {to} AND "ProviderAccountId" IS NOT NULL
            GROUP BY 1, 2
            """).ToListAsync(ct);
        var followed = await db.Database.SqlQuery<ProviderFollowedStats>($"""
            SELECT "ProviderAccountId" AS "ProviderId",
                   date_trunc({unit}, "LastSeen" AT TIME ZONE {zone}) AT TIME ZONE {zone} AS "BucketStart",
                   sum("FollowedCount") AS "Followed"
            FROM "FailedAttempts"
            WHERE "LastSeen" >= {from} AND "LastSeen" < {to} AND "FollowedCount" > 0 AND "Cause" <> {RateLimited}
            GROUP BY 1, 2
            """).ToListAsync(ct);
        var known = buckets.ToDictionary(b => (b.ProviderId, b.BucketStart));
        foreach (var f in followed)
        {
            if (!known.TryGetValue((f.ProviderId, f.BucketStart), out var b))
            {
                buckets.Add(b = new ProviderBucketStats { ProviderId = f.ProviderId, BucketStart = f.BucketStart });
            }

            b.Requests += f.Followed;
            b.ProviderErrors += f.Followed;
        }

        return [.. buckets.OrderBy(b => b.ProviderId).ThenBy(b => b.BucketStart)];
    }

    /// <summary>Time series and a ranking (most stable first) for <c>GET /api/ops/providers/stats</c>.</summary>
    public async Task<ProviderStabilityDto> StabilityAsync(DateTimeOffset? from, DateTimeOffset? to, string? bucket, DateTimeOffset now, CancellationToken ct)
    {
        var size = bucket is null ? StatsBucket.Hour
            : EnumQuery.TryParse<StatsBucket>(bucket, out var parsed) ? parsed
            : throw new ApiFaultException(400, "The bucket must be hour or day.");
        var end = to?.ToUniversalTime() ?? now;
        var start = BucketStart(from?.ToUniversalTime() ?? end - (size == StatsBucket.Hour ? TimeSpan.FromDays(1) : TimeSpan.FromDays(30)), size);
        var maxDays = size == StatsBucket.Hour ? MaxHourBucketDays : MaxDayBucketDays;
        if (start >= end)
        {
            throw new ApiFaultException(400, "The end of the time range must be after its start.");
        }

        if (end - start > TimeSpan.FromDays(maxDays) + TimeSpan.FromHours(size == StatsBucket.Hour ? 1 : 25))
        {
            throw new ApiFaultException(400, size == StatsBucket.Hour
                ? $"Hourly buckets allow at most {MaxHourBucketDays} days. Choose day for longer periods."
                : $"Choose a time range of at most {MaxDayBucketDays} days.");
        }

        var (totals, causes) = await PeriodAsync(start, end, end, ct);
        var buckets = await BucketsAsync(start, end, size, ct);
        var names = await db.ProviderAccounts.AsNoTracking().Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        ProviderRankDto[] ranking =
        [
            .. totals.Select(s => new ProviderRankDto(
                    s.ProviderId, names.GetValueOrDefault(s.ProviderId) ?? s.ProviderName ?? "Deleted provider", names.ContainsKey(s.ProviderId),
                    s.Requests, s.ProviderErrors, 1 - Rate(s.ProviderErrors, s.Requests), Rate(s.Fallbacks, s.Recorded), s.P50FirstTokenMs, s.P95FirstTokenMs,
                    [.. causes[s.ProviderId].Select(c => new ProviderCauseDto(Enum.Parse<ProviderFailureCause>(c.Cause), c.Failures))]))
                .OrderByDescending(r => r.Availability)
                .ThenBy(r => r.P95FirstTokenMs ?? int.MaxValue)
                .ThenByDescending(r => r.Requests)
                .ThenBy(r => r.Name, StringComparer.Ordinal),
        ];
        return new ProviderStabilityDto(start, end, size, size == StatsBucket.Hour ? "UTC" : TimeZone, ranking,
            [.. buckets.Select(b => new ProviderBucketDto(b.ProviderId, b.BucketStart.ToUniversalTime(), b.Requests, b.ProviderErrors,
                Rate(b.ProviderErrors, b.Requests), b.Fallbacks, b.P50FirstTokenMs, b.P95FirstTokenMs))]);
    }

    /// <summary>
    /// The status shown for a provider: disabled and an open circuit (with <paramref name="open"/> saying why) win; otherwise the share of provider errors in the
    /// last <see cref="RecentWindow"/>, once there are at least <see cref="MinimumRecentRequests"/> requests.
    /// </summary>
    public static (ProviderStatus Status, string Reason) Classify(bool isEnabled, CircuitReason? open, long recentRequests, long recentProviderErrors)
    {
        if (!isEnabled)
        {
            return (ProviderStatus.Disabled, "Disabled: the gateway sends it no requests.");
        }

        if (open is { } why)
        {
            return (ProviderStatus.CircuitOpen, why switch
            {
                CircuitReason.CredentialRejected => "The provider rejected the credential. The gateway tries other providers first, and this one again after a few minutes. Save a new credential.",
                CircuitReason.OutOfCredit => "The provider's account is out of credit. The gateway tries other providers first, and this one again after a few minutes. Add credit or raise the spending limit.",
                _ => "Circuit open: the gateway tries other providers first until the circuit closes.",
            });
        }

        if (recentRequests == 0)
        {
            return (ProviderStatus.NoRecentTraffic, "No requests in the last hour.");
        }

        var failed = string.Create(CultureInfo.InvariantCulture,
            $"{recentProviderErrors} of {recentRequests} {(recentRequests == 1 ? "request" : "requests")} failed at the provider in the last hour");
        if (recentRequests < MinimumRecentRequests)
        {
            return (ProviderStatus.Healthy, string.Create(CultureInfo.InvariantCulture,
                $"{failed}; fewer than {MinimumRecentRequests} requests are too few to judge, so only the circuit counts."));
        }

        var rate = recentProviderErrors / (double)recentRequests;
        var text = string.Create(CultureInfo.InvariantCulture, $"{failed} ({rate * 100:0.#} %).");
        return rate >= UnhealthyErrorRate ? (ProviderStatus.Unhealthy, text)
            : rate >= DegradedErrorRate ? (ProviderStatus.Degraded, text)
            : (ProviderStatus.Healthy, text);
    }

    private static double Rate(long part, long whole) => whole == 0 ? 0 : part / (double)whole;

    /// <summary>The start of the bucket containing <paramref name="at"/>: the whole hour, or Stockholm midnight.</summary>
    private static DateTimeOffset BucketStart(DateTimeOffset at, StatsBucket bucket)
    {
        if (bucket == StatsBucket.Hour)
        {
            return new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.Zero);
        }

        var local = TimeZoneInfo.ConvertTime(at, BudgetPeriods.Stockholm).Date;
        return new DateTimeOffset(local, BudgetPeriods.Stockholm.GetUtcOffset(local)).ToUniversalTime();
    }
}

using Fors.Domain;
using Fors.Domain.Pii;

namespace Fors.AdminApi.Reports;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

/// <param name="RoutingRuleId">The routing rule that decided where the request went (the last one when rules were chained); null when none applied.</param>
/// <param name="UpstreamMs">Time spent waiting on providers (failed fallback attempts included); null when no provider was called.</param>
/// <param name="TimeToFirstTokenMs">Streamed answers: time until the first event reached the client.</param>
/// <param name="GuardFlags">What the content guard flagged, e.g. request:prompt_injection or answer:S1 (categories only).</param>
/// <param name="ProviderFirstTokenMs">Streamed answers: from sending the request to the provider that answered until its first event (no fallbacks, no gateway time).</param>
/// <param name="ViaKeyId">The integration's credential key that made the request as this key (x-fors-on-behalf-of); null when the key was used itself.</param>
/// <param name="RunId">The client's opaque run id and step (x-fors-run-id, x-fors-step).</param>
/// <param name="CacheWriteInputTokens">Parts of the input and output tokens (0 on requests from before they were stored), and pictures generated.</param>
public sealed record UsageRequestDto(
    string RequestId, DateTimeOffset Timestamp, string KeyPrefix, string KeyName, string TeamName, string DepartmentName, string Endpoint,
    string RequestedModel, string? ProviderName, string? UpstreamModel, long InputTokens, long CachedInputTokens, long OutputTokens,
    int LatencyMs, int StatusCode, RequestOutcome Outcome, int FallbackCount, bool Streamed, PiiPolicy? PiiActionApplied,
    string? PiiCategories, string? ErrorCode, Guid? RoutingRuleId, string? RoutingRuleName, decimal CostUsd, int? UpstreamMs, int? TimeToFirstTokenMs,
    string? GuardFlags = null, int? ProviderFirstTokenMs = null, Guid? ViaKeyId = null, string? RunId = null, string? Step = null,
    long CacheWriteInputTokens = 0, long ReasoningTokens = 0, long AudioInputTokens = 0, long AudioOutputTokens = 0, int Images = 0);

public sealed record UsageSummaryRow(string Key, string Label, long Requests, long InputTokens, long OutputTokens, decimal CostUsd, long Errors, long Fallbacks);

/// <summary>
/// <c>MonthlyTotalsBefore</c> is set when the period reaches back before the oldest kept usage record (data retention): usage
/// before that instant comes from monthly totals, whole months that overlap the period, and grouping by day shows those
/// months as <c>yyyy-MM</c>.
/// </summary>
/// <param name="MonthlyTotalsBefore">Set when the period reaches before the oldest kept record: usage before it comes from whole-month totals.</param>
public sealed record UsageSummaryDto(
    DateTimeOffset From, DateTimeOffset To, decimal TotalCostUsd, long TotalRequests, long TotalInputTokens, long TotalOutputTokens,
    long TotalErrors, IReadOnlyList<UsageSummaryRow> Rows, DateTimeOffset? MonthlyTotalsBefore = null);

/// <param name="ActorName">Who and from where, as recorded with the entry (older entries have none of these).</param>
/// <param name="EntityName">The name of what was changed: as recorded with the entry, else as it is now; for a budget or alert its owner's. Null when it has none.</param>
public sealed record AuditEntryDto(long Id, DateTimeOffset Timestamp, string Actor, string Action, string EntityType, string? EntityId, string? Details,
    string? ActorName, string? ActorRoles, string? ActorDepartments, string? SourceAddress, string? SessionId, string? RequestId, string? UserAgent,
    string? EntityName);

/// <summary>Free requests per model that would have cost something, from <c>From</c> (never before the oldest kept usage record) to <c>To</c>.</summary>
public sealed record MissingCostsDto(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<MissingCostModelDto> Models);

/// <summary><c>BeforeFirstPrice</c>: how many of the requests came before the model had any price, and get its first one.</summary>
/// <param name="BeforeFirstPrice">Of these, how many came before the model had any price (they get its first one).</param>
public sealed record MissingCostModelDto(Guid ModelId, string Model, string ProviderName, long Requests, long BeforeFirstPrice, decimal CostUsd);

public sealed record MissingCostsRequest(DateTimeOffset? From, DateTimeOffset? To, IReadOnlyList<Guid>? ModelIds);

/// <summary><c>More</c>: the call stopped at its limit; the same call again goes on.</summary>
/// <param name="More">The call stopped at its limit: the same call again goes on.</param>
public sealed record MissingCostsFilledDto(long Requests, decimal CostUsd, bool More);

/// <summary>A request in which PII was detected (any policy except <c>Off</c>: <c>Allow</c> counts as "detected and forwarded").</summary>
/// <param name="Hints">Facts that help tell a false positive, never the values; empty on requests from before they were stored.</param>
public sealed record PiiIncidentDto(
    string RequestId, DateTimeOffset Timestamp, Guid KeyId, string KeyPrefix, string KeyName, Guid TeamId, string TeamName, Guid DepartmentId,
    string DepartmentName, string Endpoint, string RequestedModel, string? ProviderName, PiiPolicy Action, IReadOnlyList<PiiFindingDto> Categories,
    RequestOutcome Outcome, int StatusCode, string? RoutingRuleName, IReadOnlyList<PiiHints> Hints);

/// <summary>How many values of one category a request contained.</summary>
/// <param name="Category">A built-in kind (<see cref="PiiCategory"/>) or the name of an administrator's filter, which may be gone by now.</param>
public sealed record PiiFindingDto(string Category, int Count);

/// <summary>Requests (and values found) per category; a request with several categories counts once in each.</summary>
/// <param name="Category">A built-in kind (<see cref="PiiCategory"/>) or a filter's name.</param>
public sealed record PiiCategoryCountDto(string Category, long Requests, long Occurrences);

public sealed record PiiActionCountDto(PiiPolicy Action, long Requests);

/// <summary>
/// One page of incidents matching every filter, plus the breakdown per category and action for the period and owner
/// filters only (so the tiles still show every category while one is selected).
/// </summary>
public sealed record PiiIncidentReportDto(
    DateTimeOffset From, DateTimeOffset To, IReadOnlyList<PiiIncidentDto> Items, int Total, long TotalIncidents,
    IReadOnlyList<PiiCategoryCountDto> Categories, IReadOnlyList<PiiActionCountDto> Actions);

/// <summary>Average and percentiles in milliseconds; null when no request in the bucket had the timing.</summary>
public sealed record LatencyStatsDto(double? Avg, int? P50, int? P90, int? P95, int? P99);

public sealed record FirstTokenStatsDto(double? Avg, int? P50, int? P95);

/// <summary>
/// <c>/api/usage/metrics</c>: the Usage dashboard. Cost is in USD. <c>RecordsFrom</c> is
/// set when the period reaches back before the oldest kept usage record; the figures start there.
/// </summary>
/// <param name="RecordsFrom">Set when the period reaches back before the oldest kept usage record; the figures start there.</param>
public sealed record UsageMetricsDto(
    DateTimeOffset From, DateTimeOffset To, string Bucket, string TimeZone, DateTimeOffset? RecordsFrom,
    UsageMetricsTotalsDto Totals, UsageMetricsBucketDto[] Buckets, UsageModelSeriesDto[] Models);

/// <param name="Refused">Refused by the gateway: over budget, rate limited, PII blocked or rejected.</param>
/// <param name="CacheHitRate">Cached ÷ input tokens (0-1); null without input tokens.</param>
/// <param name="Overhead">The gateway's own time: latency minus time spent waiting on providers.</param>
/// <param name="TokensPerSecond">Output tokens per second of provider time.</param>
public sealed record UsageMetricsTotalsDto(
    long Requests, long Successes, long ProviderErrors, long Refused, long Cancelled, long Fallbacks, decimal CostUsd,
    long InputTokens, long CachedInputTokens, long OutputTokens, double? CacheHitRate, LatencyStatsDto Latency, LatencyStatsDto Overhead,
    FirstTokenStatsDto FirstToken, double? TokensPerSecond);

public sealed record UsageMetricsBucketDto(
    DateTimeOffset Start, long Requests, long Successes, long ProviderErrors, long Refused, long Cancelled, long Fallbacks, decimal CostUsd,
    long InputTokens, long CachedInputTokens, long OutputTokens, LatencyStatsDto Latency, LatencyStatsDto Overhead,
    double? FirstTokenAvgMs, int? FirstTokenP95Ms, double? TokensPerSecond);

/// <summary>A requested model's requests and cost per bucket (aligned with the buckets); a null model is all the others together.</summary>
/// <param name="Model">Null for all other models together.</param>
public sealed record UsageModelSeriesDto(string? Model, long Requests, decimal CostUsd, long[] RequestsPerBucket, decimal[] CostUsdPerBucket);

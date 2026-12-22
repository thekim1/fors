using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Operations;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

public sealed record CircuitRequest([property: EnumDataType(typeof(CircuitState))] CircuitState State) : AdminRequest;

public sealed record OpsHealthDto(
    DateTimeOffset CheckedAt, IReadOnlyList<ComponentHealthDto> Components, VersionsDto Versions, UsageWriterStatus? UsageWriter,
    IReadOnlyList<ProviderHealthDto> Providers);

public sealed record ComponentHealthDto(string Name, string Status, string Description);

public sealed record VersionsDto(string? AdminApi, string? Gateway, string Schema);

/// <summary>
/// A provider's status (from the last hour, see <see cref="ProviderStabilityService.Classify"/>) and its last 24 hours.
/// <c>Requests24h</c> and <c>RecentRequests</c> are the requests sent to the provider, those a fallback then answered included.
/// <c>ErrorRate24h</c> counts every request that did not succeed; <c>ProviderErrorRate24h</c> only the provider's own failures.
/// <c>P50FirstTokenMs</c>/<c>P95FirstTokenMs</c> are the provider's time to first token on streamed answers, without
/// fallbacks or gateway time (see <see cref="ProviderStabilityService"/>); null when it streamed no answers.
/// </summary>
/// <param name="P50FirstTokenMs">The provider's time to first token on streamed answers; null when it streamed none.</param>
/// <param name="ProviderErrorRate24h">Share of the last 24 h's requests that failed at the provider (5xx, timeouts, broken streams).</param>
/// <param name="Status">Computed by the admin API from the last hour; see <c>statusReason</c>.</param>
public sealed record ProviderHealthDto(
    Guid Id, string Name, ProviderType Type, DataResidency Residency, bool IsEnabled, bool IsDrained, CircuitState CircuitState,
    long Requests24h, double ErrorRate24h, double FallbackRate24h, int? P50FirstTokenMs, int? P95FirstTokenMs,
    double ProviderErrorRate24h, ProviderStatus Status, string StatusReason, long RecentRequests, long RecentProviderErrors);

/// <summary>Provider figures per bucket and a ranking over the whole period (<c>GET /api/ops/providers/stats</c>).</summary>
/// <param name="Providers">Most stable first.</param>
/// <param name="Buckets">Only buckets with traffic.</param>
public sealed record ProviderStabilityDto(
    DateTimeOffset From, DateTimeOffset To, StatsBucket Bucket, string TimeZone, IReadOnlyList<ProviderRankDto> Providers, IReadOnlyList<ProviderBucketDto> Buckets);

/// <summary>
/// A provider over the whole period. <c>Requests</c> are those sent to it and <c>ProviderErrors</c> those it failed, whether or not
/// a fallback then answered; <c>Availability</c> is 1 minus its provider error rate. <c>Causes</c>: why, most frequent first
/// (recorded from 0.16.0). <c>FallbackRate</c> is the share of the requests it answered that another provider had failed first.
/// </summary>
/// <param name="Requests">Requests sent to the provider, those a fallback then answered included.</param>
/// <param name="ProviderErrors">Requests it failed, whether or not a fallback then answered.</param>
/// <param name="Availability">1 − provider error rate over the period.</param>
/// <param name="Causes">All failed attempts by cause, most frequent first.</param>
public sealed record ProviderRankDto(
    Guid ProviderId, string Name, bool Exists, long Requests, long ProviderErrors, double Availability, double FallbackRate, int? P50FirstTokenMs, int? P95FirstTokenMs,
    IReadOnlyList<ProviderCauseDto> Causes);

/// <summary>How many attempts at a provider failed with one cause.</summary>
public sealed record ProviderCauseDto(ProviderFailureCause Cause, long Count);

/// <summary>One provider in one bucket that had traffic (buckets without traffic are left out).</summary>
public sealed record ProviderBucketDto(
    Guid ProviderId, DateTimeOffset Start, long Requests, long ProviderErrors, double ErrorRate, long Fallbacks, int? P50FirstTokenMs, int? P95FirstTokenMs);

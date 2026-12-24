using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Networking;
using Fors.Domain.Pii;
using Fors.Domain.Usage;

namespace Fors.AdminApi.Settings;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

public sealed record NetworkSettingsRequest(
    [property: Required, MaxLength(NetworkRanges.MaxEntries)] List<string> TrustedProxies) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (TrustedProxies is null)
        {
            yield break;
        }

        if (NetworkRanges.Normalize(TrustedProxies, out var canonical) is { } error)
        {
            yield return new ValidationResult(error, [nameof(TrustedProxies)]);
        }
        else if (canonical.Any(e => NetworkRanges.TryParse(e, out var n, out _) && NetworkRanges.IsEverything(n)))
        {
            // Every caller could then claim any address in X-Forwarded-For and walk past key address restrictions.
            yield return new ValidationResult("A network that covers every address (/0) cannot be a trusted proxy. Enter the proxy's own addresses.", [nameof(TrustedProxies)]);
        }
    }
}

/// <summary>A kind of personal data the administrators define.</summary>
/// <param name="Name">Shown in PII incidents and in the client's error: letters, digits, spaces, hyphens, underscores.</param>
/// <param name="Pattern">A regular expression, matched without regard to case. No lookarounds or back references.</param>
/// <param name="Placeholder">What a match is replaced with when a key's policy is Redact, without the brackets.</param>
public sealed record PiiFilterDto(
    [property: Required] string Name, [property: Required] string Pattern, [property: Required] string Placeholder,
    [property: EnumDataType(typeof(PiiFilterMode))] PiiFilterMode Mode)
{
    public PiiFilter ToFilter() => new((Name ?? "").Trim(), Pattern ?? "", (Placeholder ?? "").Trim(), Mode);

    public static PiiFilterDto Of(PiiFilter f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return new(f.Name, f.Pattern, f.Placeholder, f.Mode);
    }
}

/// <summary>Filters and exceptions as they are saved or tried out; validated alike, so a draft that can be tested can be saved.</summary>
public abstract record PiiFiltersRequest(
    [property: Required, MaxLength(PiiFilterSet.MaxFilters)] List<PiiFilterDto> Filters,
    [property: Required, MaxLength(PiiFilterSet.MaxExceptions)] List<string> Exceptions) : AdminRequest, IValidatableObject
{
    public IReadOnlyList<PiiFilter> ToFilters() => [.. Filters.Select(f => f.ToFilter())];

    public IReadOnlyList<string> ToExceptions() => [.. Exceptions.Select(e => e.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Filters is null || Exceptions is null || Filters.Count > PiiFilterSet.MaxFilters || Exceptions.Count > PiiFilterSet.MaxExceptions)
        {
            yield break; // the attributes say so
        }

        var errors = false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Filters.Count; i++)
        {
            if (Filters[i] is not { } dto)
            {
                errors = true;
                yield return new ValidationResult("A filter is missing.", [$"{nameof(Filters)}[{i}]"]);
                continue;
            }

            var filter = dto.ToFilter();
            foreach (var (error, field) in new[]
            {
                (PiiFilterSet.NameError(filter.Name) ?? (names.Add(filter.Name) ? null : "Another filter has this name."), nameof(PiiFilterDto.Name)),
                (PiiFilterSet.PatternError(filter.Pattern), nameof(PiiFilterDto.Pattern)),
                (PiiFilterSet.PlaceholderError(filter.Placeholder), nameof(PiiFilterDto.Placeholder)),
            })
            {
                if (error is not null)
                {
                    errors = true;
                    yield return new ValidationResult(error, [$"{nameof(Filters)}[{i}].{field}"]);
                }
            }
        }

        foreach (var exception in Exceptions)
        {
            if (PiiFilterSet.ExceptionError(exception) is { } error)
            {
                errors = true;
                yield return new ValidationResult(error, [nameof(Exceptions)]);
            }
        }

        if (!errors && PiiFilterSet.FindTooSlow(ToFilters()) is { } slow)
        {
            yield return new ValidationResult(
                "Together the filters are too slow for every request to run, and this one takes the most time. Start the pattern with fixed text, and avoid wide gaps such as .{0,200}.",
                [$"{nameof(Filters)}[{Filters.FindIndex(f => f.ToFilter() == slow)}].{nameof(PiiFilterDto.Pattern)}"]);
        }
    }
}

public sealed record PiiSettingsRequest(List<PiiFilterDto> Filters, List<string> Exceptions) : PiiFiltersRequest(Filters, Exceptions)
{
    /// <inheritdoc cref="EditRequest.Version"/>
    [Range(0, int.MaxValue)]
    public int? Version { get; init; }
}

/// <summary>A text to try filters on, saved or not. It is neither stored nor logged.</summary>
public sealed record PiiTestRequest(
    [property: Required, MaxLength(PiiTestRequest.MaxTextLength)] string Text, List<PiiFilterDto> Filters, List<string> Exceptions) : PiiFiltersRequest(Filters, Exceptions)
{
    public const int MaxTextLength = 20_000;
}

/// <param name="BuiltIn">What is always looked for in requests of keys with a PII policy.</param>
/// <param name="Exceptions">Email addresses, *@domain and phone numbers that are not flagged.</param>
public sealed record PiiSettingsDto(IReadOnlyList<PiiCategory> BuiltIn, IReadOnlyList<PiiFilterDto> Filters, IReadOnlyList<string> Exceptions, DateTimeOffset? UpdatedAt, int Version);

/// <param name="Category">A built-in kind (<see cref="PiiCategory"/>) or a filter's name.</param>
/// <param name="RecordOnly">Found by a filter that only records.</param>
public sealed record PiiTestMatchDto(string Category, string Value, bool RecordOnly);

/// <param name="Redacted">The text as a key with the policy Redact would send it on.</param>
public sealed record PiiTestDto(IReadOnlyList<PiiTestMatchDto> Matches, string Redacted);

/// <summary>
/// The gateway's alert webhook. <c>Configured</c> is null when the gateway does not say (unreachable, or before 0.16.0);
/// <c>Format</c>: Json, Teams or Slack. Never the address.
/// </summary>
/// <param name="Configured">null: the gateway could not be asked.</param>
public sealed record AlertSettingsDto(bool? Configured, string? Format);

/// <summary>Whether the receiver accepted the test alert, and its status code (null: it did not answer).</summary>
/// <param name="StatusCode">The receiver's status code; null when it did not answer.</param>
public sealed record AlertTestDto(bool Delivered, int? StatusCode);

public sealed record RetentionSettingsRequest(
    [property: Range(RetentionPolicy.MinimumDays, RetentionPolicy.MaximumDays)] int UsageRetentionDays,
    [property: Range(RetentionPolicy.MinimumDays, RetentionPolicy.MaximumDays)] int? AuditRetentionDays) : EditRequest;

/// <summary>
/// Retention settings and job state. <c>UsageRetainedFrom</c>: the oldest instant usage records cover (before it only monthly
/// totals exist; null until the first removal). <c>NextUsageCutoff</c>: usage, refused-credential and alert rows before it go
/// at the next run with today's settings. <c>NextAuditCutoff</c>: the same for audit entries; null when they are kept for ever.
/// </summary>
/// <param name="AuditRetentionDays">null = audit entries are kept for ever.</param>
/// <param name="UsageRetainedFrom">The oldest instant usage records cover; before it only monthly totals exist.</param>
public sealed record RetentionSettingsDto(
    int UsageRetentionDays, int? AuditRetentionDays, DateTimeOffset? UsageRetainedFrom, DateTimeOffset NextUsageCutoff, DateTimeOffset? NextAuditCutoff,
    bool Enabled, DateTimeOffset? NextRunAt, bool Running, DateTimeOffset? LastRunAt, long? LastRunDeleted, string? LastRunError, int Version);

/// <summary>
/// The connection the admin API saw for this request, to help find the proxy's address: behind the same proxy as the
/// gateway, <paramref name="RemoteAddress"/> is the proxy and <paramref name="ForwardedFor"/> what it added.
/// </summary>
public sealed record ObservedConnectionDto(string? RemoteAddress, string? ForwardedFor);

/// <param name="TrustedProxies">Reverse proxies whose X-Forwarded-For the gateway believes. Empty = the header is ignored.</param>
public sealed record NetworkSettingsDto(IReadOnlyList<string> TrustedProxies, DateTimeOffset? UpdatedAt, ObservedConnectionDto Observed, int Version);

/// <summary>
/// Turns logging of every request on or off. <c>NoTimeLimit</c>: when switched on, it stays on until it is turned off;
/// otherwise it switches itself off after <see cref="GatewaySettingsService.RequestLogDuration"/>. Ignored when switching off.
/// </summary>
public sealed record RequestLogSettingsRequest(bool LogAllRequests, bool NoTimeLimit) : AdminRequest;

/// <summary>
/// Whether the gateways log every request. <c>Active</c>: logging is on right now (switched on and not expired).
/// <c>Until</c>: when it switches itself off; null with <c>Active</c> = no time limit.
/// </summary>
/// <param name="Active">Logging every request is on right now.</param>
/// <param name="Until">When it switches itself off; null while active = no time limit.</param>
public sealed record RequestLogSettingsDto(bool Active, DateTimeOffset? Until, DateTimeOffset? UpdatedAt);

/// <summary>
/// The admin console's sign-in values (<c>GET /api/settings/sign-in</c>): each with its source (<see cref="SignInValueSources"/>),
/// and of the client secret only whether it is set and when. <c>UpdatedAt</c>: when the stored values last changed.
/// </summary>
public sealed record SignInSettingsDto(
    SignInValue<string?> Authority, SignInValue<string> ClientId, SignInSecretStatus ClientSecret, SignInValue<string> RoleClaim,
    SignInValue<string> DepartmentClaim, SignInValue<string> TeamClaim, SignInValue<string> GroupClaim, SignInValue<IReadOnlyList<string>> ExtraScopes,
    DateTimeOffset? UpdatedAt)
{
    public static SignInSettingsDto Of(EffectiveSignIn e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var stored = e.ClientSecret.Source == SignInValueSources.Wizard;
        return new(e.Authority, e.ClientId,
            // The expiry date belongs to the stored secret, so it is shown only while that secret applies.
            new SignInSecretStatus(e.ClientSecret.IsSet, e.ClientSecret.Source, e.ClientSecret.SetAt, stored ? e.ClientSecretExpiresOn : null, e.ClientSecret.Unreadable),
            e.RoleClaim, e.DepartmentClaim, e.TeamClaim, e.GroupClaim, e.ExtraScopes, e.UpdatedAt);
    }
}

/// <summary>
/// The client secret as the API shows it: never the value, encrypted or not. <c>Unreadable</c>: one is stored that the key
/// ring cannot unprotect (sign-in is then not configured). <c>Locked</c>: the deployment sets it.
/// </summary>
/// <param name="ExpiresOn"><c>yyyy-mm-dd</c>, a reminder entered with a stored secret; null for a deployment secret.</param>
public sealed record SignInSecretStatus(bool Set, string Source, DateTimeOffset? SetAt, DateOnly? ExpiresOn, bool Unreadable)
{
    public bool Locked => Source == SignInValueSources.Deployment;
}

using Fors.AdminApi.Common;
using Fors.Domain;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>How serious an unlisted model is (docs/model-availability.md, <i>What an unlisted model affects</i>).</summary>
public enum UnlistedSeverity
{
    Notice = 0,
    Warning = 1,
    Critical = 2,
}

/// <summary>A route or routing rule that uses an unlisted model, and whether it still has a working target.</summary>
public sealed record UnlistedModelUse(Guid Id, string Name, bool IsEnabled, bool HasWorkingTarget);

/// <summary>A model its provider no longer lists, with what it affects.</summary>
public sealed record UnlistedModelDto(
    Guid Id, string Name, string PublicName, Guid ProviderId, string ProviderName, string UpstreamModel, ModelKind Kind, bool IsEnabled,
    DateTimeOffset UnlistedSince, bool Acknowledged, UnlistedSeverity Severity, UnlistedModelUse[] Routes, UnlistedModelUse[] RoutingRules,
    int Keys, long Requests7d);

/// <summary><c>POST /api/providers/{id}/discover-models</c>: the models the provider offers, and those it no longer lists.</summary>
public sealed record DiscoveryResultDto(DiscoveredModel[] Models, UnlistedModelDto[] Unlisted);

public sealed record AcknowledgeUnlistedRequest(bool Acknowledged) : AdminRequest;

public sealed record ReplaceModelRequest(Guid ReplacementId) : AdminRequest;

/// <summary>The names of the routes and routing rules a replacement changed.</summary>
public sealed record ReplaceModelResultDto(string[] Routes, string[] RoutingRules);

public sealed record ModelEnabledRequest(bool Enabled) : AdminRequest;

/// <summary>A provider's last model-list check.</summary>
public sealed record ProviderModelCheckDto(Guid Id, string Name, DateTimeOffset? CheckedAt, string? Error);

/// <summary>
/// The nightly availability check. <c>LastRunAt</c>, <c>Checked</c>, <c>Failed</c>, <c>NewlyUnlisted</c>, <c>Disabled</c>
/// and <c>Error</c> describe this admin API instance's last run; <c>Providers</c> come from the database.
/// </summary>
public sealed record ModelAvailabilityStatusDto(
    bool Enabled, DateTimeOffset? LastRunAt, int Checked, int Failed, int NewlyUnlisted, int Disabled, string? Error,
    DateTimeOffset? NextRunAt, bool Running, ProviderModelCheckDto[] Providers);

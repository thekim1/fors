using Fors.AdminApi.Common;
using Fors.AdminApi.Catalog.Discovery;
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
/// <param name="HasWorkingTarget">Some target (or fallback) other than unlisted or disabled models still works.</param>
public sealed record UnlistedModelUse(Guid Id, string Name, bool IsEnabled, bool HasWorkingTarget);

/// <summary>A model its provider no longer lists, with what it affects.</summary>
/// <param name="Keys">Keys that are not revoked naming the model in their allowed models.</param>
/// <param name="Requests7d">Requests it served or failed in the last 7 days.</param>
public sealed record UnlistedModelDto(
    Guid Id, string Name, string PublicName, Guid ProviderId, string ProviderName, string UpstreamModel, ModelKind Kind, bool IsEnabled,
    DateTimeOffset UnlistedSince, bool Acknowledged, UnlistedSeverity Severity, UnlistedModelUse[] Routes, UnlistedModelUse[] RoutingRules,
    int Keys, long Requests7d);

/// <summary><c>POST /api/providers/{id}/discover-models</c>: the models the provider offers, and those it no longer lists.</summary>
public sealed record DiscoveryResultDto(DiscoveredModel[] Models, UnlistedModelDto[] Unlisted);

public sealed record AcknowledgeUnlistedRequest(bool Acknowledged) : AdminRequest;

public sealed record ModelEnabledRequest(bool Enabled) : AdminRequest;

/// <summary>A provider's last model-list check.</summary>
public sealed record ProviderModelCheckDto(Guid Id, string Name, DateTimeOffset? CheckedAt, string? Error);

/// <summary>
/// The daily availability check. <c>LastRunAt</c>, <c>Checked</c>, <c>Failed</c>, <c>NewlyUnlisted</c>, <c>Disabled</c>
/// and <c>Error</c> describe this admin API instance's last run; <c>Providers</c> come from the database.
/// </summary>
/// <param name="Enabled">Admin:CheckModelAvailability.</param>
/// <param name="Checked">Providers whose list was read completely at the last run.</param>
/// <param name="RanElsewhere">Another admin API instance did the last run, so this one has no figures of it.</param>
public sealed record ModelAvailabilityStatusDto(
    bool Enabled, DateTimeOffset? LastRunAt, int Checked, int Failed, int NewlyUnlisted, int Disabled, string? Error,
    DateTimeOffset? NextRunAt, bool Running, ProviderModelCheckDto[] Providers, bool RanElsewhere = false);

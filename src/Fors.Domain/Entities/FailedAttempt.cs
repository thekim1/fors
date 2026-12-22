namespace Fors.Domain.Entities;

/// <summary>
/// Failed attempts at a provider, counted per (model, cause, status) over a short interval. A usage record names only the
/// provider that answered or failed last; these rows are what the others did. Nothing of the request or of the provider's
/// error text is kept.
/// </summary>
public sealed class FailedAttempt
{
    public long Id { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public Guid ProviderAccountId { get; set; }
    public required string ProviderName { get; set; }

    /// <summary>Null when more kinds of failure than the gateway counts apart happened in the interval.</summary>
    public Guid? ModelDeploymentId { get; set; }

    public string? UpstreamModel { get; set; }
    public ProviderFailureCause Cause { get; set; }
    public int StatusCode { get; set; }

    /// <summary>Every failed attempt.</summary>
    public int Count { get; set; }

    /// <summary>
    /// Those of <see cref="Count"/> that another attempt followed. The usage record then names the provider of the later
    /// attempt, so these are the failures statistics add to the usage records; the others are already in them.
    /// </summary>
    public int FollowedCount { get; set; }
}

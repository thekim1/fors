using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Routing;
using Fors.Domain.Usage;
using Fors.Domain.Pii;
using Fors.Gateway.Budgets;

namespace Fors.Gateway.Requests;

/// <summary>What one request (or live session) has collected on its way through the pipeline, for its usage record.</summary>
internal sealed class RequestState(string requestId, GatewayEndpoint endpoint, long startTimestamp)
{
    public string RequestId { get; } = requestId;
    public GatewayEndpoint Endpoint { get; } = endpoint;
    public long StartTimestamp { get; } = startTimestamp;
    public VirtualKey? Key { get; set; }

    /// <summary>The integration's credential key that made the request as <see cref="Key"/>; null when the key was presented itself.</summary>
    public VirtualKey? ViaKey { get; set; }

    /// <summary>The client's opaque run id and step (<see cref="GatewayHeaders.RunId"/>, <see cref="GatewayHeaders.Step"/>).</summary>
    public string? RunId { get; set; }
    public string? Step { get; set; }

    /// <summary>Sets <see cref="Key"/>, <see cref="ViaKey"/> and the run metadata after authentication.</summary>
    public void Authenticated(HttpRequest request, AuthenticatedKey key)
    {
        Key = key.Key;
        ViaKey = key.Via;
        (RunId, Step) = RequestHeaders.ReadRunMetadata(request);
    }
    public string? RequestedModel { get; set; }

    /// <summary>The request's residency ceiling (<see cref="GatewayHeaders.MaxResidency"/>); null = none.</summary>
    public DataResidency? MaxResidency { get; set; }

    /// <summary>What the request sends and asks for, estimated: charged when the client leaves before the answer (<see cref="RequestEstimates"/>).</summary>
    public TokenUsage Sent { get; set; }

    /// <summary>The parameters of the body that the team's or key's request policy set; null without a policy.</summary>
    public HashSet<string>? PolicyParameters { get; set; }

    /// <summary>What a provider charged for its complete answer; still charged when the request fails after it.</summary>
    public TokenUsage Answered { get; set; }
    public bool Streamed { get; set; }
    public int Fallbacks { get; set; }
    public PiiPolicy? PiiAction { get; set; }
    public string? PiiCategories { get; set; }
    public PiiHints PiiHints { get; set; }

    /// <summary>All of <see cref="PiiCategories"/> was found by filters that only record.</summary>
    public bool PiiOnlyRecorded { get; set; }

    /// <summary>What the content guard flagged (<c>request:…</c>, <c>answer:…</c>), for the usage record.</summary>
    public string? GuardFlags { get; set; }
    public BudgetReservation? Reservation { get; set; }
    public AppliedRule? Rule { get; set; }

    /// <summary>The deployment of the current (or last) attempt.</summary>
    public ModelDeployment? Deployment { get; set; }

    /// <summary>Set by the one <see cref="RequestAccounting.AccountAsync"/> call that counts.</summary>
    public bool Accounted { get; set; }

    /// <summary>
    /// <see cref="TimeProvider.GetTimestamp"/> ticks spent waiting on providers: every attempt, failed fallbacks included,
    /// and the relayed stream. Null when no provider was called (the request was refused first, or a live session).
    /// </summary>
    public long? UpstreamTicks { get; private set; }

    /// <summary>When the first stream event was sent to the client; 0 when none was (not streamed, or failed first).</summary>
    public long FirstEventTimestamp { get; set; }

    /// <summary>When the current (or last) attempt was sent to its provider.</summary>
    public long AttemptTimestamp { get; set; }

    /// <summary>When the first stream event arrived from the provider that answered; 0 when none did.</summary>
    public long ProviderFirstEventTimestamp { get; set; }

    public void AddUpstreamTime(long ticks) => UpstreamTicks = (UpstreamTicks ?? 0) + ticks;
}

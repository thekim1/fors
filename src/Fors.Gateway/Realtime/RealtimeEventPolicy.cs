using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Pii;
using Fors.Domain.Providers;
using Fors.Domain.Routing;
using Fors.Gateway.Requests;
using Fors.Gateway.Routing;

namespace Fors.Gateway.Realtime;

/// <summary>
/// The gateway's rules for client events in a live session: model names are the gateway's (the client never names an
/// upstream model), tools the provider runs itself (MCP) need the key's permission, and text goes through the key's PII
/// policy. The session's routing was decided at connect, so PII that may only go on-prem is refused rather than rerouted.
/// </summary>
public sealed class RealtimeEventPolicy(
    ModelDeployment session,
    Func<string, ModelDeployment?> resolveTranscriptionModel,
    PiiPolicy piiPolicy,
    bool onPrem,
    bool allowProviderTools = false,
    PiiFilterSet? piiFilters = null)
{
    private readonly Dictionary<PiiCategory, int> _pii = [];
    private readonly Dictionary<string, int> _piiFiltersFound = new(StringComparer.Ordinal);

    /// <summary>The rules of a session with <paramref name="session"/> for <paramref name="key"/>.</summary>
    internal static RealtimeEventPolicy For(RequestState state, VirtualKey key, CatalogSnapshot snapshot, ModelDeployment session)
    {
        // An input transcription model the client picks must be one the key may use, on this provider, and eligible.
        var provider = session.ProviderAccount!;
        var transcription = new RoutingConstraints(state.Endpoint, RouteSelector.EffectiveResidencies(key.AllowedResidencies, null, state.MaxResidency), null, key.AllowedProviders);
        return new RealtimeEventPolicy(session, name => SameProviderTranscription(snapshot, key, provider, transcription, name),
            key.PiiPolicy, provider.Residency == DataResidency.OnPrem, key.AllowProviderTools, snapshot.PiiFilters);
    }

    /// <summary>The separately priced model transcribing the input of a conversation session now, once the client chose one.</summary>
    public ModelDeployment? TranscriptionDeployment { get; private set; }

    /// <summary>The key's policy, once PII was found in any event.</summary>
    public PiiPolicy? PiiApplied { get; private set; }

    public PiiHints PiiHints { get; private set; }

    public string? PiiCategories => new PiiScanResult(_pii, _piiFiltersFound).Summary;

    /// <summary>Applies the rules to <paramref name="evt"/> (rewriting it in place). Returns audio bytes found, or a rejection.</summary>
    public (GatewayError? Rejection, long AudioBytes) Apply(JsonObject evt, RealtimeClientEvent kind)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (kind == RealtimeClientEvent.SessionUpdate)
        {
            if (evt["session"] is JsonObject config && RewriteModels(config) is { } refused)
            {
                return (refused, 0);
            }

            if (evt.ContainsKey("model"))
            {
                // GDM/vLLM's session.update carries the model at the top level; it is pinned to the routed model even
                // when a session object is sent too, so a client cannot switch to a model it was not authorised for.
                evt["model"] = session.UpstreamModel;
            }
        }

        if (!allowProviderTools && kind is RealtimeClientEvent.SessionUpdate or RealtimeClientEvent.ResponseCreate &&
            ProviderFeaturePolicy.ProviderTool((evt["session"] ?? evt["response"])?["tools"], anthropic: false) is { } tool)
        {
            return (GatewayError.ProviderFeatureNotAllowed(new ProviderFeatureRefusal(Storage: false, tool)), 0);
        }

        var audio = kind is RealtimeClientEvent.ConversationItemCreate or RealtimeClientEvent.ResponseCreate ? AudioBytes(evt) : 0;
        if (piiPolicy == PiiPolicy.Off)
        {
            return (null, audio);
        }

        var scan = PiiJsonScanner.Scan(evt, redact: piiPolicy == PiiPolicy.Redact, piiFilters);
        if (!scan.HasPii)
        {
            return (null, audio);
        }

        foreach (var (category, count) in scan.Counts)
        {
            _pii[category] = _pii.GetValueOrDefault(category) + count;
        }

        foreach (var (name, count) in scan.Filters ?? new Dictionary<string, int>())
        {
            _piiFiltersFound[name] = _piiFiltersFound.GetValueOrDefault(name) + count;
        }

        PiiHints |= scan.Hints;

        // As for a request: what is only recorded goes on unchanged. The session's record says the strictest that happened.
        PiiApplied = scan.OnlyRecorded ? PiiApplied ?? PiiPolicy.Allow : piiPolicy;
        return PiiJsonScanner.Decide(piiPolicy, scan) switch
        {
            PiiDecision.Block => (GatewayError.EventPiiBlocked(scan.Summary), 0),
            PiiDecision.ForwardOnPremOnly when !onPrem => (GatewayError.EventPiiNeedsOnPrem(scan.Summary), 0),
            _ => (null, audio),
        };
    }

    private GatewayError? RewriteModels(JsonObject config)
    {
        if (config["model"] is JsonValue)
        {
            config["model"] = session.UpstreamModel;
        }

        // GA: session.audio.input.transcription; beta and transcription_session.update: session.input_audio_transcription.
        foreach (var transcription in new[] { config["audio"]?["input"]?["transcription"], config["input_audio_transcription"] })
        {
            if (transcription is not JsonObject t || t["model"] is not JsonValue value || !value.TryGetValue<string>(out var requested))
            {
                continue;
            }

            if (session.Kind is ModelKind.Transcription or ModelKind.SpeechTranslation)
            {
                t["model"] = session.UpstreamModel;
                continue;
            }

            if (resolveTranscriptionModel(requested) is not { } deployment)
            {
                return GatewayError.TranscriptionModelNotAllowed(requested);
            }

            t["model"] = deployment.UpstreamModel;
            TranscriptionDeployment = deployment;
        }

        return null;
    }

    /// <summary>
    /// The input transcription model a conversation session asks for in <c>session.update</c>: a speech-to-text alias or
    /// model the key may use, served by the session's provider (the audio is already there) and eligible like any route
    /// target (enabled, provider available, within the key's provider and residency allow-lists).
    /// </summary>
    private static ModelDeployment? SameProviderTranscription(CatalogSnapshot snapshot, VirtualKey key, ProviderAccount provider, RoutingConstraints constraints, string name)
    {
        var resolved = snapshot.Resolve(name);
        if (resolved is not { Kind: ModelKind.Transcription } || !resolved.IsAllowedFor(key))
        {
            return null;
        }

        foreach (var target in resolved.Targets)
        {
            if (target.ModelDeployment is { } deployment && deployment.ProviderAccountId == provider.Id && RouteSelector.IsEligible(deployment, constraints))
            {
                return deployment;
            }
        }

        return null;
    }

    /// <summary>Audio sent inside conversation items (<c>input_audio</c> parts) rather than appended to the buffer.</summary>
    private static long AudioBytes(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Sum(p => p.Key == "audio" && p.Value is JsonValue v && v.TryGetValue<string>(out var s) ? RealtimeEvents.Base64Bytes(s) : AudioBytes(p.Value)),
        JsonArray array => array.Sum(AudioBytes),
        _ => 0,
    };
}

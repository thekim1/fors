using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.ContentGuard;
using Fors.Domain.Entities;
using Fors.Domain.Pii;
using Fors.Domain.Providers;
using Fors.Domain.Requests;
using Fors.Gateway.Budgets;
using Fors.Gateway.Routing;

namespace Fors.Gateway.Requests;

/// <summary>
/// The data-plane pipeline: authenticate → parse → resolve model → rate limit → PII guard → route →
/// reserve budget → call provider(s) with fallback → account. When no routing rule can apply to the key, the budget is
/// reserved together with the rate limit, in one round trip to Redis. Request and response content is only held
/// in memory for the duration of the call and is never logged or persisted. Live sessions
/// (<see cref="RealtimeRequestHandler"/>) share the stages: the key in <see cref="RequestAuthenticator"/>, rate limits and budgets in
/// <see cref="RequestAdmission"/>, the models in <see cref="RequestRouting"/>, refusals in <see cref="RequestRefusals"/>. Reading the request is in
/// <see cref="RequestBodyReader"/>, the usage and budget estimates in <see cref="RequestEstimates"/>, the content guard in
/// <see cref="ContentGuardStage"/>, the provider calls in <see cref="ProviderAttempts"/> and accounting in
/// <see cref="RequestAccounting"/>. Once the key is authenticated, every path accounts exactly once and leaves nothing reserved.
/// </summary>
public sealed class GatewayRequestHandler(
    RequestAuthenticator authenticator, RequestAdmission admission, RequestRouting routes, RequestRefusals refusals,
    RequestBodyReader bodies,
    ContentGuardStage guard,
    ProviderAttempts attempts,
    GatewayCatalog catalog,
    IRouteResolver router,
    IOptionsMonitor<GatewayOptions> options,
    TimeProvider time)
{
    // A repeated property is refused (400): the parsed tree would otherwise fail later with a 500, and a provider reading the
    // last value could see a different model or text than the one checked here.
    internal static readonly JsonDocumentOptions JsonOptions = new() { MaxDepth = 64, AllowDuplicateProperties = false };

    /// <summary>How the rate limit and the budget were admitted.</summary>
    private enum Admission
    {
        /// <summary>The request was refused; the answer has been written.</summary>
        Refused,

        /// <summary>Within the rate limit; the budget is reserved when the candidates are known.</summary>
        RateLimitOnly,

        /// <summary>Within the rate limit, and the budget is reserved.</summary>
        WithBudget,
    }

    public async Task HandleAsync(HttpContext http, GatewayEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(http);
        var ct = http.RequestAborted;
        var info = GatewayEndpoints.Info(endpoint);
        var state = new RequestState(RequestIdMiddleware.Get(http), endpoint, time.GetTimestamp());
        var now = time.GetUtcNow();

        // 1. Authenticate the virtual key.
        if (await authenticator.AuthenticateAsync(http, endpoint, now, ct) is not { } authenticated)
        {
            return;
        }

        state.Authenticated(http.Request, authenticated);

        // From here on the request has an owner: whatever happens, it ends in one usage record and holds no budget.
        try
        {
            await RunAsync(http, state, info, authenticated, now, ct);
        }
        catch (Exception ex) when (!state.Accounted)
        {
            if (!await refusals.AccountUnexpectedAsync(http, state, ex))
            {
                throw;
            }
        }
    }

    /// <summary>Everything after authentication. An exception that leaves it is accounted by <see cref="HandleAsync"/>.</summary>
    private async Task RunAsync(HttpContext http, RequestState state, GatewayEndpointInfo info, AuthenticatedKey authenticated, DateTimeOffset now, CancellationToken ct)
    {
        var endpoint = info.Endpoint;
        // With x-fors-on-behalf-of, the request is made as the assigned key from here on (docs/integrations.md).
        var key = authenticated.Key;

        // 1b. The request's residency ceiling (optional; required by keys with RequireMaxResidency), before the body is read.
        if (RequestHeaders.ReadMaxResidency(http.Request, authenticated, out var ceiling) is { } ceilingError)
        {
            await refusals.RejectAsync(http, state, ceilingError, RequestOutcome.Rejected);
            return;
        }

        state.MaxResidency = ceiling;

        // 1c. A key at its limit is refused before its request is read and parsed, as far as this instance knows. Step 4 decides.
        if (await admission.RefuseEarlyAsync(http, state, key))
        {
            return;
        }

        using var inProgress = admission.Enter(key);

        // 2. Read the request, and check what can be checked without the catalogue.
        var (read, readError) = await bodies.ReadAsync(http, info.Format, key.Id, ct);
        using var request = read;
        if (request is null)
        {
            if (readError == GatewayError.TooManyLargeRequests)
            {
                http.Response.Headers.RetryAfter = GatewayError.OutageRetryAfterSeconds;
            }

            await refusals.RejectAsync(http, state, readError!, RequestOutcome.Rejected);
            return;
        }

        var body = request.Body;
        if (body["model"] is not JsonValue modelValue || !modelValue.TryGetValue<string>(out var model) || string.IsNullOrWhiteSpace(model))
        {
            await refusals.RejectAsync(http, state, GatewayError.MissingModel, RequestOutcome.Rejected);
            return;
        }

        state.RequestedModel = ModelNames.Truncate(model);
        var attachments = request.FindAttachments(key.AttachmentPolicy);
        if (NotAllowed(info, key, body, attachments) is { } notAllowed)
        {
            await refusals.RejectAsync(http, state, notAllowed, RequestOutcome.Rejected);
            return;
        }

        // 3. Resolve model alias and check the key's allow-list and endpoint compatibility.
        var snapshot = await catalog.GetAsync(ct);
        var resolution = router.ResolveModel(snapshot, key, endpoint, model);
        if (resolution.Rejection is { } modelRejection)
        {
            await refusals.RejectAsync(http, state, modelRejection, RequestOutcome.Rejected);
            return;
        }

        var requested = resolution.Model;
        // Issued now so it is pipelined with the rate-limit call below instead of costing its own round trip.
        var circuitPrefetch = requested is null ? null : router.PrefetchCircuits(requested, ct);

        // 4. Rate limits (requests and tokens per minute), and the budget with them when it can be.
        state.Sent = RequestEstimates.Sent(info, request, attachments, options.CurrentValue);
        var stream = info.SupportsStreaming && RequestRewriter.IsStreaming(body);
        // The team's and key's request policy, applied in 7a; needed now when the budget estimate is made here.
        var policy = info.Format is RequestFormat.AudioUpload or RequestFormat.ImageUpload ? null : RequestPolicy.Merge(key.Team?.RequestPolicy, key.RequestPolicy);
        var applicable = BudgetService.ApplicableBudgets(snapshot, key);
        var admitted = await AdmitAsync(http, state, info, snapshot, key, requested, body, stream, policy, applicable, now, ct);
        if (admitted == Admission.Refused)
        {
            return;
        }

        // 5. PII guard (optional per key).
        DataResidency? restrictTo = null;
        bool? piiDetected = null;
        if (key.PiiPolicy != PiiPolicy.Off)
        {
            var decision = ScanForPii(http, state, key.PiiPolicy, body, snapshot.PiiFilters);
            if (decision == PiiDecision.Block)
            {
                await refusals.RejectAsync(http, state, GatewayError.PiiBlocked(state.PiiCategories), RequestOutcome.PiiBlocked);
                return;
            }

            piiDetected = state.PiiAction is not null && !state.PiiOnlyRecorded;
            restrictTo = decision == PiiDecision.ForwardOnPremOnly ? DataResidency.OnPrem : null;
        }

        // 5b. Content guard (optional per key): after the PII guard, so it reads the redacted text; before routing, so a
        //     refused request costs nothing more.
        if (key.ContentGuardPolicy != ContentGuardPolicy.Off && !await guard.GuardRequestAsync(http, state, snapshot, key, body, ct))
        {
            return;
        }

        // 6. Routing rules (optional): conditions on the request may rewrite where it goes. Everything below
        //    (provider allow-list, residency, PII restriction, health) still applies to the models the rules chose.
        if (piiDetected is null && snapshot.Rules.Count > 0 && snapshot.Rules.References("pii_detected"))
        {
            piiDetected = PiiJsonScanner.Scan(body, redact: false, snapshot.PiiFilters) is { HasPii: true, OnlyRecorded: false }; // signal only: no policy action is taken
        }

        var routing = await routes.ApplyRoutingAsync(http, state, snapshot, key, model, body, state.Sent.InputTokens, piiDetected, ct);

        // 7. Candidate providers in attempt order.
        state.Streamed = stream;
        var route = await routes.SelectRouteAsync(http, state, snapshot, key, model, requested, routing, restrictTo, stream, circuitPrefetch, ct,
            RequestEstimates.ContextTokens(info, state.Sent, body), RequestRouting.SessionAffinity(http, body, key));
        if (route is not { } selected)
        {
            return;
        }

        // 7a. The team's and key's request policy (output-token cap, system prompt, parameter defaults and overrides).
        //     After the PII guard and the rules, which see what the client sent; before the budget estimate it changes.
        var clientAsksForAdvanced = endpoint == GatewayEndpoint.DocumentConversion && GdmDocumentQuality.RequestsAdvanced(body); // for 7b, before the policy changes it
        if (policy is not null)
        {
            state.PolicyParameters = new HashSet<string>(StringComparer.Ordinal);
            state.Sent = RequestEstimates.WithPolicyPrompt(state.Sent, info, RequestPolicies.Apply(body, endpoint, policy, state.PolicyParameters));
        }

        // 7b. GDM bills quality=advanced as docling-advanced: a plain docling deployment would be charged the standard price. A client that
        //     asks for it is told so, unless its policy holds it to another quality. What only the policy asks for is left out in step 9.
        if (clientAsksForAdvanced && selected.Candidates.Any(c => GdmDocumentQuality.BillsAdvancedAsStandard(c.ModelDeployment!, body)))
        {
            await refusals.RejectAsync(http, state, GatewayError.DocumentQualityAdvanced(GdmDocumentQuality.AdvancedModel), RequestOutcome.Rejected);
            return;
        }

        // 8. Budget reservation across key, team and förvaltning, unless it was made in step 4.
        if (admitted == Admission.RateLimitOnly)
        {
            var expected = RequestEstimates.Expected(info, state.Sent, body, options.CurrentValue);
            var budget = RequestEstimates.ForBudget(selected.Candidates, expected, applicable, now);
            if (await admission.TryReserveAsync(http, state, applicable, budget.Usd, ct, budget.Tokens, budget.Residencies) is null)
            {
                return;
            }
        }

        // 9. Attempt candidates in order.
        await attempts.RunAsync(http, state, snapshot, request, selected, ct);
    }

    /// <summary>Why the endpoint or the key does not allow this request, or null. May remove storage fields from the body.</summary>
    private static GatewayError? NotAllowed(GatewayEndpointInfo info, VirtualKey key, JsonObject body, AttachmentScan attachments)
    {
        if (info.IsImage && RequestRewriter.IsStreaming(body))
        {
            return GatewayError.ImageStreamingNotSupported;
        }

        // Files are base64 the PII guard cannot read, so sensitive keys may refuse them.
        if (AttachmentScanner.Disallowed(key.AttachmentPolicy, attachments.Kinds) is var refused and not AttachmentKinds.None)
        {
            return GatewayError.AttachmentNotAllowed(refused, key.AttachmentPolicy == AttachmentPolicy.ImagesOnly);
        }

        // Provider tools and storage: fields that send the conversation beyond the provider's region or keep it there.
        return ProviderFeaturePolicy.Apply(body, info.Endpoint, key.AllowProviderTools, key.AllowProviderStorage) is { } feature
            ? GatewayError.ProviderFeatureNotAllowed(feature)
            : null;
    }

    /// <summary>
    /// Checks the rate limit, and reserves the budget in the same round trip when no routing rule can apply to the key: the
    /// model cannot change then, so the estimate is known now, as the most expensive target the request may use (a PII
    /// restriction or the context window can only narrow them). A request refused later releases the reservation when it is accounted.
    /// </summary>
    private async Task<Admission> AdmitAsync(HttpContext http, RequestState state, GatewayEndpointInfo info, CatalogSnapshot snapshot, VirtualKey key,
        ResolvedModel? requested, JsonObject body, bool stream, RequestPolicy? policy, IReadOnlyList<Budget> applicable, DateTimeOffset now, CancellationToken ct)
    {
        if (requested is not null && applicable.Count > 0 && RequestAdmission.HasRateLimit(key)
            && !snapshot.Rules.AnyFor(key.Id, snapshot.KeyLineage(key.Id), key.TeamId, key.Team?.DepartmentId)
            && router.EligibleTargets(requested, key, info.Endpoint, stream, state.MaxResidency) is { Count: > 0 } eligible)
        {
            var (promptCharacters, counts) = RequestPolicies.Preview(body, info.Endpoint, policy);
            var expected = RequestEstimates.Expected(info, RequestEstimates.WithPolicyPrompt(state.Sent, info, promptCharacters), counts, options.CurrentValue);
            var budget = RequestEstimates.ForBudget(eligible, expected, applicable, now);
            return await admission.AdmitAsync(http, state, key, applicable, budget.Usd, budget.Tokens, budget.Residencies, ct) ? Admission.WithBudget : Admission.Refused;
        }

        return await admission.AcquireRateLimitAsync(http, state, key, ct) ? Admission.RateLimitOnly : Admission.Refused;
    }

    /// <summary>
    /// Scans the body for personal data (redacting it when the policy says so) and reports what was found in the usage record
    /// and in <c>x-fors-pii</c>.
    /// </summary>
    private static PiiDecision ScanForPii(HttpContext http, RequestState state, PiiPolicy policy, JsonObject body, PiiFilterSet filters)
    {
        var scan = PiiJsonScanner.Scan(body, redact: policy == PiiPolicy.Redact, filters);
        var decision = PiiJsonScanner.Decide(policy, scan);
        state.PiiCategories = scan.Summary;
        state.PiiHints = scan.Hints;
        if (scan.HasPii)
        {
            // Found only by filters that record: the request goes on unchanged, which is what Allow says.
            state.PiiOnlyRecorded = scan.OnlyRecorded;
            state.PiiAction = scan.OnlyRecorded ? PiiPolicy.Allow : policy;
            http.Response.Headers[GatewayHeaders.Pii] = decision switch
            {
                PiiDecision.ForwardRedacted => "redacted",
                PiiDecision.Block => "blocked",
                PiiDecision.ForwardOnPremOnly => "rerouted-onprem",
                _ => "detected",
            };
        }

        return decision;
    }
}

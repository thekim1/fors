using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.ContentGuard;
using Fors.Domain.Entities;
using Fors.Domain.Routing;
using Fors.Domain.Usage;
using Fors.Gateway.Budgets;
using Fors.Gateway.Realtime;
using Fors.Gateway.Routing;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Requests;

/// <summary>
/// Live audio (OpenAI Realtime protocol over WebSocket). The usual pipeline runs once, at connect: key, attachment
/// policy, model, rate limit, routing rules, candidates and a budget reservation; the provider connection is opened
/// before the client's handshake is accepted, so every refusal (and every fallback) happens as a plain HTTP answer.
/// The session is then relayed, metered and checked against its budgets until either side closes it
/// (<see cref="RealtimeSessions"/>), and accounted as one usage record.
/// </summary>
public sealed class RealtimeRequestHandler(
    RequestAuthenticator authenticator, RequestAdmission admission, RequestRouting routes, ProviderOutcomes outcomes, RequestRefusals refusals,
    RequestAccounting accounting,
    GatewayCatalog catalog,
    IRouteResolver router,
    IRealtimeConnector connector,
    RealtimeSessions sessions,
    IOptionsMonitor<GatewayOptions> options,
    TimeProvider time)
{
    /// <summary>Client headers passed on to the provider: the protocol version of beta Realtime clients.</summary>
    private static readonly string[] RealtimeHeaders = ["OpenAI-Beta"];

    public async Task HandleAsync(HttpContext http, GatewayEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(http);
        var ct = http.RequestAborted;
        var state = new RequestState(RequestIdMiddleware.Get(http), endpoint, time.GetTimestamp()) { Streamed = true };
        var now = time.GetUtcNow();
        if (await authenticator.AuthenticateAsync(http, endpoint, now, ct) is not { } authenticated)
        {
            return;
        }

        state.Authenticated(http.Request, authenticated);

        // From here on the session has an owner: whatever happens, it ends in one usage record and holds no budget.
        try
        {
            await OpenAsync(http, state, authenticated, ct);
        }
        catch (Exception ex) when (!state.Accounted)
        {
            if (!await refusals.AccountUnexpectedAsync(http, state, ex))
            {
                throw;
            }
        }
    }

    /// <summary>Checks the request, chooses the models and runs the session. An exception that leaves it is accounted by <see cref="HandleAsync"/>.</summary>
    private async Task OpenAsync(HttpContext http, RequestState state, AuthenticatedKey authenticated, CancellationToken ct)
    {
        var endpoint = state.Endpoint;
        var settings = options.CurrentValue.Realtime;
        // With x-fors-on-behalf-of, the request is made as the assigned key from here on (docs/integrations.md).
        var key = authenticated.Key;
        if (RequestHeaders.ReadMaxResidency(http.Request, authenticated, out var ceiling) is { } ceilingError)
        {
            await refusals.RejectAsync(http, state, ceilingError, RequestOutcome.Rejected);
            return;
        }

        state.MaxResidency = ceiling;
        if (!http.WebSockets.IsWebSocketRequest)
        {
            await refusals.RejectAsync(http, state, GatewayError.WebSocketRequired, RequestOutcome.Rejected);
            return;
        }

        var model = http.Request.Query["model"].ToString();
        if (string.IsNullOrWhiteSpace(model))
        {
            await refusals.RejectAsync(http, state, GatewayError.SessionModelMissing, RequestOutcome.Rejected);
            return;
        }

        state.RequestedModel = ModelNames.Truncate(model);
        if (AttachmentScanner.Disallowed(key.AttachmentPolicy, AttachmentKinds.Audio) is var refused and not AttachmentKinds.None)
        {
            await refusals.RejectAsync(http, state, GatewayError.SessionAudioNotAllowed(refused), RequestOutcome.Rejected);
            return;
        }

        var snapshot = await catalog.GetAsync(ct);
        var resolution = router.ResolveModel(snapshot, key, endpoint, model);
        if (resolution.Rejection is { } modelRejection)
        {
            await refusals.RejectAsync(http, state, modelRejection, RequestOutcome.Rejected);
            return;
        }

        var circuitPrefetch = resolution.Model is null ? null : router.PrefetchCircuits(resolution.Model, ct);
        if (!await admission.AcquireRateLimitAsync(http, state, key, ct, inFlight: false)) // sessions have their own limit
        {
            return;
        }

        // Routing rules see the query parameters (never credentials); there is no content to scan at connect.
        var query = http.Request.Query
            .Where(q => !q.Key.Equals("model", StringComparison.OrdinalIgnoreCase))
            .Select(q => KeyValuePair.Create(q.Key, q.Value.ToString()))
            .ToList();
        var routing = snapshot.Rules.Count == 0
            ? RoutingDecision.Empty
            : await routes.ApplyRoutingAsync(http, state, snapshot, key, model, QueryParameters(query), 0, false, ct);

        var route = await routes.SelectRouteAsync(http, state, snapshot, key, model, resolution.Model, routing, null, false, circuitPrefetch, ct);
        if (route is not { } selected)
        {
            return;
        }

        if (!await sessions.TryOpenSlotAsync(key.Id, state.RequestId, settings, ct))
        {
            await refusals.RejectAsync(http, state, GatewayError.TooManySessions(settings.MaxSessionsPerKey), RequestOutcome.RateLimited);
            return;
        }

        try
        {
            await RunAsync(http, state, key, snapshot, selected, query, settings, ct);
        }
        finally
        {
            await sessions.CloseSlotAsync(key.Id, state.RequestId);
        }
    }

    /// <summary>Reserves budget, connects both sides, runs the session and accounts it.</summary>
    private async Task RunAsync(HttpContext http, RequestState state, VirtualKey key, CatalogSnapshot snapshot,
        SelectedRoute route, List<KeyValuePair<string, string>> query, RealtimeOptions settings, CancellationToken ct)
    {
        // A block of minutes is reserved now, at the dearest candidate's price, and topped up while the session runs.
        var now = time.GetUtcNow();
        var estimate = route.Candidates.Max(t => CostCalculator.Calculate(SessionBudget.Block(settings), t.ModelDeployment!.PriceAt(now)));
        var applicable = BudgetService.ApplicableBudgets(snapshot, key);
        var reservation = await admission.TryReserveAsync(http, state, applicable, estimate, ct, 0,
            [.. route.Candidates.Select(t => t.ModelDeployment!.ProviderAccount!.Residency)]);
        if (reservation is null)
        {
            return;
        }

        using var upstream = await ConnectAsync(http, state, snapshot, route, query, ct);
        if (upstream is null)
        {
            return;
        }

        var deployment = state.Deployment!;
        using var client = await AcceptAsync(http, state, deployment, snapshot);
        if (client is null)
        {
            return;
        }

        await outcomes.RecordSuccessAsync(state, deployment.ProviderAccount!);
        var session = sessions.Create(state, key, snapshot, deployment, new SessionReservation(reservation, applicable, estimate), settings);
        try
        {
            var end = SessionEnd.Of(await sessions.RunAsync(session, client, upstream, ct));
            await accounting.AccountAsync(state, deployment, session.Usage, end.Status, end.Outcome, end.ErrorCode, snapshot, session.CostUsd);
        }
        catch (Exception ex) when (!state.Accounted)
        {
            // Bill what the session used before it broke, then let the shared handling answer or abort.
            if (!await refusals.AccountUnexpectedAsync(http, state, ex, session.Usage, session.CostUsd))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Connects to the first candidate that accepts the session, before the client's handshake is accepted. Null when none did:
    /// the client has its answer and the request is accounted.
    /// </summary>
    private async Task<WebSocket?> ConnectAsync(HttpContext http, RequestState state, CatalogSnapshot snapshot, SelectedRoute route,
        List<KeyValuePair<string, string>> query, CancellationToken ct)
    {
        var headers = RealtimeHeaders
            .Where(h => http.Request.Headers.ContainsKey(h))
            .Select(h => KeyValuePair.Create(h, http.Request.Headers[h].ToString()))
            .ToList();
        var candidates = route.Candidates;
        ProviderFailure? lastFailure = null;
        for (var i = 0; i < candidates.Count; i++)
        {
            var deployment = candidates[i].ModelDeployment!;
            var provider = deployment.ProviderAccount!;
            var followed = i < candidates.Count - 1;
            state.Fallbacks = i;
            state.Deployment = deployment;
            if (!outcomes.TryGetCredential(snapshot, provider, out var credential))
            {
                lastFailure = ProviderFailure.CredentialUnavailable;
                outcomes.RecordAttempt(deployment, lastFailure, followed);
                continue;
            }

            WebSocket? socket;
            ProviderFailure? failure;
            try
            {
                (socket, failure) = await connector.ConnectAsync(new RealtimeCall(provider, deployment, state.Endpoint, credential, query, headers), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await accounting.AccountAsync(state, deployment, default, 499, RequestOutcome.ClientCancelled, null, snapshot);
                return null;
            }

            if (failure is null)
            {
                return socket;
            }

            if (!failure.CanFallBack)
            {
                ResponseHeaders.SetRouting(http, deployment, i);
                await GatewayErrors.WriteAsync(http, state.Endpoint, GatewayError.SessionRejectedByProvider(failure.StatusCode), options.CurrentValue.ErrorDocsUrl);
                await accounting.AccountAsync(state, deployment, default, failure.StatusCode, RequestOutcome.ProviderError, GatewayErrorCodes.ProviderRejected, snapshot);
                return null;
            }

            await outcomes.RecordFailureAsync(state, deployment, failure, followed);
            lastFailure = failure;
        }

        await refusals.RejectAllFailedAsync(http, state, candidates.Count, route.ModelName, lastFailure is null ? [] : [lastFailure]);
        return null;
    }

    /// <summary>Accepts the client's handshake. Null when the client left meanwhile; the request is then accounted.</summary>
    private async Task<WebSocket?> AcceptAsync(HttpContext http, RequestState state, ModelDeployment deployment, CatalogSnapshot snapshot)
    {
        ResponseHeaders.SetRouting(http, deployment, state.Fallbacks);
        try
        {
            return await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
            {
                SubProtocol = http.WebSockets.WebSocketRequestedProtocols.Contains("realtime") ? "realtime" : null,
                KeepAliveInterval = TimeSpan.FromSeconds(30),
            });
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException)
        {
            await accounting.AccountAsync(state, deployment, default, 499, RequestOutcome.ClientCancelled, null, snapshot);
            return null;
        }
    }

    private static JsonObject QueryParameters(List<KeyValuePair<string, string>> query)
    {
        var parameters = new JsonObject();
        foreach (var (name, value) in query)
        {
            parameters[name] = value;
        }

        return parameters;
    }
}

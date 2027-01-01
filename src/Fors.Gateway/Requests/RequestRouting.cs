using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Routing;
using Fors.Gateway.Budgets;
using Fors.Gateway.Routing;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Requests;

/// <summary>The models chosen for a request, as an ordered attempt list, and the name failures are reported under.</summary>
internal readonly record struct SelectedRoute(IReadOnlyList<RouteTarget> Candidates, string ModelName);

/// <summary>Which models a request goes to, in which order: the routing rules, then the targets that may take it.</summary>
public sealed class RequestRouting(
    IRouteResolver router, BudgetService budgets, IRateLimiter rateLimiter, IOptions<CircuitBreakerOptions> circuitOptions, RequestRefusals refusals)
{
    private static readonly HashSet<string> HiddenHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization", "proxy-authorization", "x-api-key", "api-key", "cookie", "set-cookie",
    };

    /// <summary>Request fields that carry prompt content; never exposed to routing conditions.</summary>
    private static readonly HashSet<string> ContentFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "messages", "input", "prompt", "system", "instructions", "tools", "contents",
        "state", "questions", "images", "videos", "media_kwargs", "series", "pastCovariates", "knownCovariates",
    };

    /// <summary>
    /// The estimate may exceed a model's context window by this much before the model is skipped: it is counted from the
    /// body's bytes (JSON syntax included), so it runs high for prompts in English and low for Swedish.
    /// </summary>
    private const double ContextWindowMargin = 1.1;

    /// <summary>
    /// Evaluates the routing rules (when there are any) and reports the rules that applied in <c>x-fors-rule</c>.
    /// <paramref name="parameters"/> holds what conditions may read: the body, or a session's query parameters.
    /// </summary>
    internal async Task<RoutingDecision> ApplyRoutingAsync(HttpContext http, RequestState state, CatalogSnapshot snapshot, VirtualKey key, string model,
        JsonObject parameters, long promptTokens, bool? piiDetected, CancellationToken ct)
    {
        if (snapshot.Rules.Count == 0)
        {
            return RoutingDecision.Empty;
        }

        var routing = snapshot.Rules.Evaluate(
            await BuildRoutingContextAsync(http, snapshot, key, state.Endpoint, model, parameters, promptTokens, piiDetected, ct), Random.Shared);
        if (routing.Applied.Count > 0)
        {
            state.Rule = routing.Applied[^1];
            http.Response.Headers[GatewayHeaders.Rule] = string.Join(',', routing.Applied.Select(a => a.RuleId.ToString("D")));
        }

        return routing;
    }

    /// <summary>
    /// What keeps a conversation on one server (so its prompt cache is reused): the <c>x-fors-session</c> header, else
    /// OpenAI's <c>prompt_cache_key</c> body parameter, or the session id of Claude Code. Null when the client sends none. Scoped to the key, so two
    /// applications using the same session name do not share a target by accident (they would not share a cache either).
    /// </summary>
    internal static string? SessionAffinity(HttpContext http, JsonObject body, VirtualKey key)
    {
        var session = http.Request.Headers[GatewayHeaders.Session].ToString();
        if (string.IsNullOrEmpty(session) && body["prompt_cache_key"] is JsonValue v && v.TryGetValue<string>(out var cacheKey))
        {
            session = cacheKey;
        }

        if (string.IsNullOrEmpty(session))
        {
            session = http.Request.Headers[GatewayHeaders.ClaudeCodeSession].ToString();
        }

        return string.IsNullOrEmpty(session) || session.Length > 200 ? null : $"{key.Id:N}:{session}";
    }

    /// <summary>
    /// Turns the routing decision into models and orders their eligible targets. Returns the candidates in attempt order, or null when the
    /// request was refused. With <paramref name="estimatedInputTokens"/>, models whose context window the prompt clearly exceeds are
    /// skipped (a route's larger fallback model takes it); when none is left the request is refused with <c>context_length_exceeded</c>
    /// instead of failing at the provider.
    /// </summary>
    internal async Task<SelectedRoute?> SelectRouteAsync(HttpContext http, RequestState state, CatalogSnapshot snapshot, VirtualKey key, string model,
        ResolvedModel? requested, RoutingDecision routing, DataResidency? restrictTo, bool stream, CircuitPrefetch? prefetch, CancellationToken ct,
        long estimatedInputTokens = 0, string? affinity = null)
    {
        var plan = router.Plan(snapshot, key, state.Endpoint, model, requested, routing);
        if (plan.Rejection is { } planRejection)
        {
            await refusals.RejectAsync(http, state, planRejection, RequestOutcome.Rejected);
            return null;
        }

        var selection = await router.SelectCandidatesAsync(plan.Models, key, state.Endpoint, restrictTo, stream, ct, prefetch, affinity, state.MaxResidency);
        if (selection.Rejection is { } selectionRejection)
        {
            if (selectionRejection.StatusCode == 503 && state.MaxResidency is not null && restrictTo is null)
            {
                // Targets within the ceiling exist but are drained or disabled: the caller waits instead of retrying with
                // a wider ceiling (a 403 says none is configured).
                http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(circuitOptions.Value.BreakDuration.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            }

            await refusals.RejectAsync(http, state, selectionRejection, RequestOutcome.Rejected);
            return null;
        }

        var candidates = selection.Candidates;
        if (estimatedInputTokens > 0 && candidates.Any(t => !Fits(t, estimatedInputTokens)))
        {
            var fitting = candidates.Where(t => Fits(t, estimatedInputTokens)).ToList();
            if (fitting.Count == 0)
            {
                var largest = candidates.Max(t => t.ModelDeployment!.ContextWindow ?? 0);
                await refusals.RejectAsync(http, state, GatewayError.ContextTooLong(plan.Models[0].Name, estimatedInputTokens, largest), RequestOutcome.Rejected);
                return null;
            }

            candidates = fitting;
        }

        return new SelectedRoute(candidates, plan.Models[0].Name);

        static bool Fits(RouteTarget target, long tokens) =>
            target.ModelDeployment!.ContextWindow is not { } window || tokens <= window * ContextWindowMargin;
    }

    /// <summary>
    /// What routing conditions may see. Credentials and prompt content are never included, and the budget and token
    /// lookups only happen when an enabled rule mentions them.
    /// </summary>
    private async Task<RoutingContext> BuildRoutingContextAsync(HttpContext http, CatalogSnapshot snapshot, VirtualKey key, GatewayEndpoint endpoint, string model, JsonObject body, long promptTokens, bool? piiDetected, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in http.Request.Headers)
        {
            if (!HiddenHeaders.Contains(name))
            {
                var text = value.ToString();
                headers[name] = text.Length > 512 ? text[..512] : text;
            }
        }

        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, node) in body)
        {
            if (node is JsonValue scalar && !ContentFields.Contains(name))
            {
                parameters[name] = scalar.TryGetValue<bool>(out var flag) ? flag
                    : scalar.TryGetValue<double>(out var number) ? number
                    : scalar.TryGetValue<string>(out var text) ? (text.Length > 512 ? text[..512] : text)
                    : null;
            }
        }

        double? budgetUsed = null;
        if (snapshot.Rules.References("budget_used"))
        {
            budgetUsed = await budgets.PeekUsedPercentAsync(BudgetService.ApplicableBudgets(snapshot, key), ct);
        }

        double? tokensUsed = null;
        if (snapshot.Rules.References("tokens_used"))
        {
            tokensUsed = await rateLimiter.PeekTokensUsedPercentAsync(key.Id, key.TokensPerMinute, ct);
        }

        return new RoutingContext
        {
            Model = model,
            Endpoint = GatewayEndpoints.Info(endpoint).RoutingName,
            Headers = headers,
            Params = parameters,
            KeyId = key.Id,
            KeyLineage = snapshot.KeyLineage(key.Id),
            KeyName = key.Name,
            TeamId = key.TeamId,
            TeamName = key.Team?.Name,
            DepartmentId = key.Team?.DepartmentId,
            DepartmentName = key.Team?.Department?.Name,
            BudgetUsed = budgetUsed,
            TokensUsed = tokensUsed,
            PiiDetected = piiDetected,
            PromptTokens = promptTokens,
        };
    }
}

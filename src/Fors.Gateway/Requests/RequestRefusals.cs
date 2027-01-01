using System.Globalization;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Requests;

/// <summary>Answers a request that ends without a provider's answer, and accounts it.</summary>
public sealed partial class RequestRefusals(RequestAccounting accounting, IOptionsMonitor<GatewayOptions> options, ILogger<GatewayRequestHandler> logger)
{
    // Logs under the GatewayRequestHandler category: operators set that category's level
    // (Logging__LogLevel__Fors.Gateway.Requests.GatewayRequestHandler, docs/runbook.md) to see every request.

    /// <summary>Answers with <paramref name="error"/> without accounting it (endpoints that record no usage, such as the model list).</summary>
    internal Task WriteErrorAsync(HttpContext http, GatewayEndpoint endpoint, GatewayError error) =>
        GatewayErrors.WriteAsync(http, endpoint, error, options.CurrentValue.ErrorDocsUrl);

    /// <summary>Answers with <paramref name="error"/> and accounts the refused request.</summary>
    internal async Task RejectAsync(HttpContext http, RequestState state, GatewayError error, RequestOutcome outcome)
    {
        await GatewayErrors.WriteAsync(http, state.Endpoint, error, options.CurrentValue.ErrorDocsUrl);
        await accounting.AccountAsync(state, null, default, error.StatusCode, outcome, error.Code, null);
    }

    /// <summary>Postgres or Redis is away, so the key or its budget cannot be checked: 503 with <c>Retry-After</c>, accounted as a refused request.</summary>
    internal Task RejectOutageAsync(HttpContext http, RequestState state)
    {
        http.Response.Headers.RetryAfter = GatewayError.OutageRetryAfterSeconds;
        return RejectAsync(http, state, GatewayError.ServiceUnavailable, RequestOutcome.Rejected);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId} refused: Postgres or Redis cannot be reached ({ExceptionType})")]
    private static partial void LogOutage(ILogger logger, string exceptionType, string requestId);

    /// <summary>
    /// Every attempt failed (<paramref name="candidates"/> counts retries too): 504 when the last one timed out, else 502. The usage record names the last provider tried
    /// (nothing is charged), so a provider that is down shows up in the provider statistics instead of only in its circuit.
    /// A provider that is paused is tried last, so the last failure does not say whether the request is worth another try: any that may pass does.
    /// <c>Retry-After</c> is the shortest wait that one of those asked for, when each of them asked for one.
    /// </summary>
    internal async Task RejectAllFailedAsync(HttpContext http, RequestState state, int candidates, string modelName, IReadOnlyList<ProviderFailure> failures)
    {
        var lastFailure = failures.Count == 0 ? null : failures[^1];
        var passing = failures.Where(f => f.MayPass).ToList();
        if (passing.Count > 0 && passing.All(f => f.RetryAfter is not null))
        {
            http.Response.Headers.RetryAfter = AnthropicProtocol.WholeSeconds(passing.Min(f => f.RetryAfter!.Value));
        }

        state.Fallbacks = Math.Max(0, candidates - 1);
        http.Response.Headers[GatewayHeaders.Fallbacks] = state.Fallbacks.ToString(CultureInfo.InvariantCulture);
        var error = GatewayError.AllProvidersFailed(lastFailure?.StatusCode == 504, candidates, modelName, lastFailure?.Reason) with { ShouldRetry = passing.Count > 0 };
        await GatewayErrors.WriteAsync(http, state.Endpoint, error, options.CurrentValue.ErrorDocsUrl);
        await accounting.AccountAsync(state, state.Deployment, default, error.StatusCode, RequestOutcome.ProviderError, error.Code, null);
    }

    /// <summary>
    /// An exception escaped after authentication: account it (releasing what was reserved and recording the usage) and
    /// answer 500 if nothing was sent yet. Returns false when the exception should still propagate (the answer had
    /// started, so the connection has to be aborted). Charged is <paramref name="usage"/> (a live session's so far), else what a provider
    /// had answered before the failure (<see cref="RequestState.Answered"/>).
    /// </summary>
    internal async Task<bool> AccountUnexpectedAsync(HttpContext http, RequestState state, Exception ex, TokenUsage? usage = null, decimal? costUsd = null)
    {
        var used = usage ?? state.Answered;
        if (ClientLeft(http, ex))
        {
            await accounting.AccountAsync(state, state.Deployment, used, 499, RequestOutcome.ClientCancelled, null, null, costUsd);
            return true;
        }

        // Refused, not failed: no provider had any part in it, and the client may try again. With an answer already given it is recorded as below.
        if (StoreOutage.IsOutage(ex) && state.Deployment is null && !http.Response.HasStarted)
        {
            LogOutage(logger, ex.GetType().Name, state.RequestId);
            await RejectOutageAsync(http, state);
            return true;
        }

        LogUnexpectedFailure(logger, ex, state.RequestId);
        await accounting.AccountAsync(state, state.Deployment, used, 500, RequestOutcome.ProviderError, GatewayErrorCodes.InternalError, null, costUsd);
        if (http.Response.HasStarted)
        {
            return false;
        }

        await GatewayErrors.WriteAsync(http, state.Endpoint, GatewayError.InternalError, options.CurrentValue.ErrorDocsUrl);
        return true;
    }

    /// <summary>Whether <paramref name="ex"/> only says that the client closed the connection.</summary>
    internal static bool ClientLeft(HttpContext http, Exception ex) =>
        ex is OperationCanceledException or IOException && http.RequestAborted.IsCancellationRequested;

    [LoggerMessage(Level = LogLevel.Error, Message = "Request {RequestId} failed unexpectedly; its budget reservation was released and the usage recorded")]
    private static partial void LogUnexpectedFailure(ILogger logger, Exception ex, string requestId);
}

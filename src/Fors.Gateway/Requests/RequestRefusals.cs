using System.Globalization;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Gateway.Routing;
using Fors.Infrastructure.Providers;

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

    /// <summary>
    /// Every attempt failed (<paramref name="candidates"/> counts retries too): 504 when the last one timed out, else 502. The usage record names the last provider tried
    /// (nothing is charged), so a provider that is down shows up in the provider statistics instead of only in its circuit.
    /// </summary>
    internal async Task RejectAllFailedAsync(HttpContext http, RequestState state, int candidates, string modelName, ProviderFailure? lastFailure)
    {
        state.Fallbacks = Math.Max(0, candidates - 1);
        http.Response.Headers[GatewayHeaders.Fallbacks] = state.Fallbacks.ToString(CultureInfo.InvariantCulture);
        var error = GatewayError.AllProvidersFailed(lastFailure?.StatusCode == 504, candidates, modelName, lastFailure?.Reason);
        await GatewayErrors.WriteAsync(http, state.Endpoint, error, options.CurrentValue.ErrorDocsUrl);
        await accounting.AccountAsync(state, state.Deployment, default, error.StatusCode, RequestOutcome.ProviderError, error.Code, null);
    }

    /// <summary>
    /// An exception escaped after the budget reservation: account it (releasing the reservation and recording the usage)
    /// and answer 500 if nothing was sent yet. Returns false when the exception should still propagate (the answer had
    /// started, so the connection has to be aborted).
    /// </summary>
    internal async Task<bool> AccountUnexpectedAsync(HttpContext http, RequestState state, CatalogSnapshot snapshot, Exception ex,
        TokenUsage usage = default, decimal? costUsd = null)
    {
        if (ex is OperationCanceledException && http.RequestAborted.IsCancellationRequested)
        {
            await accounting.AccountAsync(state, state.Deployment, usage, 499, RequestOutcome.ClientCancelled, null, snapshot, costUsd);
            return true;
        }

        LogUnexpectedFailure(logger, ex, state.RequestId);
        await accounting.AccountAsync(state, state.Deployment, usage, 500, RequestOutcome.ProviderError, GatewayErrorCodes.InternalError, snapshot, costUsd);
        if (http.Response.HasStarted)
        {
            return false;
        }

        await GatewayErrors.WriteAsync(http, state.Endpoint, GatewayError.InternalError, options.CurrentValue.ErrorDocsUrl);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Request {RequestId} failed unexpectedly; its budget reservation was released and the usage recorded")]
    private static partial void LogUnexpectedFailure(ILogger logger, Exception ex, string requestId);
}

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Gateway.Routing;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Requests;

/// <summary>
/// What the gateway learns about a provider from each attempt: its circuit and cooldown, failed attempts, stream stalls and account alerts.
/// Also hands out the provider's credential. Nothing here fails a request.
/// </summary>
public sealed partial class ProviderOutcomes(
    CredentialProtector credentials, ICircuitBreakerStore circuits, IOptions<CircuitBreakerOptions> circuitOptions, FailedAttemptRecorder failedAttempts,
    AlertNotifier alerts, GatewayMetrics metrics, ILogger<GatewayRequestHandler> logger)
{
    // Logs under the GatewayRequestHandler category: operators set that category's level
    // (Logging__LogLevel__Fors.Gateway.Requests.GatewayRequestHandler, docs/runbook.md) to see every request.

    /// <summary>The provider's decrypted credential (cached per catalogue snapshot). False when it cannot be decrypted.</summary>
    internal bool TryGetCredential(CatalogSnapshot snapshot, ProviderAccount provider, out string? credential)
    {
        try
        {
            credential = snapshot.Credentials.Get(provider, credentials);
            return true;
        }
        catch (CryptographicException)
        {
            LogCredentialUnavailable(logger, provider.Name);
            credential = null;
            return false;
        }
    }

    /// <summary>
    /// Logs and counts a failed attempt; <paramref name="followed"/>: another attempt comes after it. A rejected credential or an
    /// empty account pauses the provider for <see cref="Infrastructure.Stores.CircuitBreakerOptions.AccountPauseDuration"/>, so
    /// the next requests start with a provider that can answer. A transient failure with <c>Retry-After</c> puts the
    /// deployment on cooldown for that long (capped by <see cref="Infrastructure.Stores.CircuitBreakerOptions.MaxRetryAfter"/>): the provider
    /// said when to come back, so it is a quota rather than a health problem and does not count against the provider's
    /// circuit; other transient failures do. The circuit store being unavailable does not fail the request.
    /// </summary>
    internal async Task RecordFailureAsync(RequestState state, ModelDeployment deployment, ProviderFailure failure, bool followed)
    {
        var provider = deployment.ProviderAccount!;
        LogProviderFailed(logger, state.RequestId, provider.Name, failure.StatusCode, failure.Reason);
        RecordAttempt(deployment, failure, followed);
        if (failure.PausesProvider)
        {
            alerts.EnqueueAccountFailure(provider, failure.Cause);
        }

        try
        {
            var pause = circuitOptions.Value.AccountPauseDuration;
            if (failure.PausesProvider && pause > TimeSpan.Zero)
            {
                LogProviderPaused(logger, state.RequestId, provider.Name, failure.Cause, (long)pause.TotalSeconds);
                await circuits.PauseAsync(provider.Id, failure.Cause == ProviderFailureCause.OutOfCredit ? CircuitReason.OutOfCredit : CircuitReason.CredentialRejected,
                    pause, CancellationToken.None);
                return;
            }

            if (!failure.CountsAgainstCircuit)
            {
                return;
            }

            var maxCooldown = circuitOptions.Value.MaxRetryAfter;
            if (failure.RetryAfter is { } retryAfter && maxCooldown > TimeSpan.Zero)
            {
                var cooldown = retryAfter < maxCooldown ? retryAfter : maxCooldown;
                LogDeploymentCooldown(logger, state.RequestId, provider.Name, deployment.UpstreamModel, (long)cooldown.TotalMilliseconds);
                await circuits.CoolDownAsync(deployment.Id, cooldown, CancellationToken.None);
                return;
            }

            await circuits.RecordFailureAsync(provider.Id, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCircuitStoreFailed(logger, ex.GetType().Name, state.RequestId);
        }
    }

    /// <summary>
    /// Counts a failed attempt in memory (<see cref="FailedAttemptRecorder"/>). A provider type that does not serve the
    /// endpoint is not a failure of the provider.
    /// </summary>
    internal void RecordAttempt(ModelDeployment deployment, ProviderFailure failure, bool followed)
    {
        if (failure.Kind != FailureKind.Unsupported)
        {
            failedAttempts.Record(deployment, failure.Cause, failure.StatusCode, followed);
        }
    }

    internal async Task RecordSuccessAsync(RequestState state, ProviderAccount provider)
    {
        try
        {
            await circuits.RecordSuccessAsync(provider.Id, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCircuitStoreFailed(logger, ex.GetType().Name, state.RequestId);
        }
    }

    /// <summary>One stream's gap figures as metrics, and a log line when the provider stalled (so a slow request can be found by id).</summary>
    internal void RecordStreamGaps(RequestState state, ModelDeployment deployment, in StreamGaps gaps)
    {
        if (gaps.Events < 2)
        {
            return;
        }

        var provider = deployment.ProviderAccount!.Name;
        metrics.StreamGaps(provider, state.Endpoint, gaps.MaxUpstream.TotalMilliseconds, gaps.MaxWrite.TotalMilliseconds, gaps.Stalls);
        if (gaps.Stalls > 0)
        {
            LogStreamStalled(logger, state.RequestId, provider, gaps.Stalls, (long)gaps.MaxUpstream.TotalMilliseconds, (long)gaps.MaxWrite.TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId}: provider {Provider} failed with {Status} ({Reason}); trying next")]
    private static partial void LogProviderFailed(ILogger logger, string requestId, string provider, int status, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId}: provider {Provider} asked to retry {UpstreamModel} after {CooldownMs} ms; it goes last until then")]
    private static partial void LogDeploymentCooldown(ILogger logger, string requestId, string provider, string upstreamModel, long cooldownMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId}: provider {Provider} is paused ({Cause}); it goes last for {PauseSeconds} s, then one request tries it again")]
    private static partial void LogProviderPaused(ILogger logger, string requestId, string provider, ProviderFailureCause cause, long pauseSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId}: circuit breaker store unavailable ({ExceptionType}); provider health not recorded")]
    private static partial void LogCircuitStoreFailed(ILogger logger, string exceptionType, string requestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Request {RequestId}: stream from {Provider} stalled {Stalls} time(s); longest wait for the provider {MaxUpstreamGapMs} ms, longest client write {MaxWriteMs} ms")]
    private static partial void LogStreamStalled(ILogger logger, string requestId, string provider, int stalls, long maxUpstreamGapMs, long maxWriteMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Credential for provider {Provider} cannot be decrypted (Data Protection key ring missing?)")]
    private static partial void LogCredentialUnavailable(ILogger logger, string provider);
}

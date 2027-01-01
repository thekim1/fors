using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Domain.Requests;
using Fors.Domain.Usage;
using Fors.Gateway.Routing;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Requests;

/// <summary>
/// The provider part of the pipeline: calls the selected candidates in order, relays the first answer (complete or streamed)
/// to the client, and accounts the outcome.
/// </summary>
public sealed partial class ProviderAttempts(
    ProviderOutcomes outcomes, RequestRefusals refusals,
    RequestAccounting accounting,
    ContentGuardStage guard,
    DeploymentLoad load,
    IEnumerable<IProviderAdapter> adapters,
    UsageWriter usageWriter,
    IOptionsMonitor<GatewayOptions> options,
    TimeProvider time,
    ILogger<GatewayRequestHandler> logger)
{
    /// <summary>A burst larger than this is sent in parts, so a provider that never pauses does not fill the memory.</summary>
    private const int MaxUnflushedBytes = 16 * 1024;

    // Logs under the GatewayRequestHandler category, like the other stages (docs/runbook.md).
    private readonly ProviderAdapterLookup _adapters = new(adapters);

    /// <summary>
    /// Calls the candidates in order, falling back while nothing has been sent to the client, and accounts the outcome.
    /// The last candidate is retried after a passing failure (<see cref="RetryOptions"/>). <c>x-fors-fallbacks</c> and
    /// the usage record count every extra attempt.
    /// </summary>
    internal async Task RunAsync(HttpContext http, RequestState state, CatalogSnapshot snapshot, RequestBody request, SelectedRoute route, CancellationToken ct)
    {
        var body = request.Body;
        var candidates = route.Candidates;
        var clientWantsStreamUsage = (body["stream_options"] as JsonObject)?["include_usage"] is JsonValue iu && iu.TryGetValue<bool>(out var wants) && wants;
        var anthropic = GatewayEndpoints.Info(state.Endpoint).IsAnthropic ? RequestHeaders.ReadAnthropic(http.Request, state.Key!) : null;
        List<ProviderFailure>? failures = null;
        var retry = options.CurrentValue.Retry;
        var retriesLeft = retry.MaxRetries;
        var attempt = 0;
        RewrittenFields? original = null;
        var ignored = new HashSet<string>(StringComparer.Ordinal); // parameters that the current candidate's model does not have
        for (var i = 0; i < candidates.Count; i++)
        {
            var deployment = candidates[i].ModelDeployment!;
            var provider = deployment.ProviderAccount!;
            state.Fallbacks = attempt++;
            state.Deployment = deployment;

            if (!outcomes.TryGetCredential(snapshot, provider, out var credential))
            {
                (failures ??= []).Add(ProviderFailure.CredentialUnavailable);
                outcomes.RecordAttempt(deployment, ProviderFailure.CredentialUnavailable, followed: i < candidates.Count - 1);
                continue;
            }

            // The rewrite changes a few fields of the body; what the client sent in them is put back for the next candidate. (A clone
            // of the body would copy a large prompt out of its pooled buffer.) A retry of the last candidate reuses its body, and what was left
            // out of it: the rewrite for the same deployment gives the same result.
            if (original is not null)
            {
                original.Restore(body);
                ignored.Clear();
            }

            original = i == candidates.Count - 1 ? null : RequestRewriter.Save(body);
            RequestRewriter.Apply(body, state.Endpoint, deployment.UpstreamModel, deployment.ParameterProfile, state.Streamed, ignored);
            if (state.Endpoint == GatewayEndpoint.DocumentConversion)
            {
                GdmDocumentQuality.Match(body, deployment, ignored);
            }

            ProviderResult result;
            // In flight until the attempt ends (a relayed stream included); feeds least-loaded balancing.
            using var lease = load.Start(deployment.Id);
            var sent = time.GetTimestamp();
            state.AttemptTimestamp = sent;
            try
            {
                result = await _adapters.Resolve(provider.Type)
                    .SendAsync(new ProviderCall(provider, deployment, state.Endpoint, body, state.Streamed, credential, clientWantsStreamUsage, request.Upload,
                        options.CurrentValue.PromptCaching,
                        // Only while another provider can take over: a slow answer is better than none.
                        state.Streamed && i < candidates.Count - 1 ? options.CurrentValue.StreamStartTimeout : TimeSpan.Zero,
                        options.CurrentValue.StreamIdleTimeout, options.CurrentValue.MaxResponseBodyBytes, state.PolicyParameters, ignored, anthropic), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                state.AddUpstreamTime(time.GetTimestamp() - sent);
                await accounting.AccountAsync(state, deployment, state.Sent, 499, RequestOutcome.ClientCancelled, null, snapshot);
                return;
            }

            // Failed attempts count too: time spent waiting on providers is not gateway overhead.
            // A stream has sent its first event here.
            var answered = time.GetTimestamp();
            state.AddUpstreamTime(answered - sent);
            if (result is not ProviderFailure { Kind: FailureKind.Unsupported }) // not sent: says nothing about the provider
            {
                lease.Complete(result is not ProviderFailure { Kind: not FailureKind.ClientError }, time.GetElapsedTime(sent, answered));
            }

            if (result is not ProviderFailure { CanFallBack: true })
            {
                ResponseHeaders.SetIgnored(http, ignored);
            }

            switch (result)
            {
                // A request that only this provider cannot take goes to the next one; after the last one the client is told why.
                case ProviderFailure failure when failure.CanFallBack && !(failure.AnotherMayAccept && i == candidates.Count - 1):
                    var last = i == candidates.Count - 1;
                    var again = last && failure.IsRetryable && retriesLeft > 0;
                    await outcomes.RecordFailureAsync(state, deployment, failure, followed: !last || again);
                    (failures ??= []).Add(failure);
                    if (again)
                    {
                        var delay = RetryDelay(retry, retry.MaxRetries - retriesLeft);
                        retriesLeft--;
                        LogRetrying(logger, state.RequestId, provider.Name, (long)delay.TotalMilliseconds);
                        await Task.Delay(delay, time, ct);
                        i--; // the same candidate again
                    }

                    continue;

                case ProviderFailure failure:
                    await RelayClientErrorAsync(http, state, deployment, failure, snapshot, ct);
                    return;

                case ProviderJsonResult json:
                    using (json)
                    using (usageWriter.TrackPending())
                    {
                        await RelayAnswerAsync(http, state, deployment, json, snapshot, ct);
                    }

                    return;

                case ProviderStreamResult streamResult:
                    using (streamResult)
                    {
                        state.ProviderFirstEventTimestamp = answered;
                        request.ReleaseJson(); // sent, and no other candidate can take over from here
                        await outcomes.RecordSuccessAsync(state, provider);
                        await RelayStreamAsync(http, state, deployment, streamResult, snapshot, ct);
                    }

                    return;
            }
        }

        // 10. Every candidate failed.
        await refusals.RejectAllFailedAsync(http, state, attempt, route.ModelName, failures ?? []);
    }

    /// <summary>A request the provider refused (e.g. an invalid parameter): retrying elsewhere would fail the same way.</summary>
    private async Task RelayClientErrorAsync(HttpContext http, RequestState state, ModelDeployment deployment, ProviderFailure failure, CatalogSnapshot snapshot, CancellationToken ct)
    {
        ResponseHeaders.SetRouting(http, deployment, state.Fallbacks);
        ResponseHeaders.SetPassedOn(http, failure);
        // Only the provider's message, type, code and param are passed on, and Anthropic's error_code (ProviderErrors).
        http.Response.StatusCode = failure.StatusCode;
        http.Response.ContentType = "application/json; charset=utf-8";
        await http.Response.WriteAsync(ProviderErrors.ClientBody(state.Endpoint, failure.Body, state.RequestId), ct);

        await accounting.AccountAsync(state, deployment, default, failure.StatusCode, RequestOutcome.ProviderError, GatewayErrorCodes.ProviderRejected, snapshot);
    }

    /// <summary>A complete answer: checked by the content guard, sent with its cost, then accounted.</summary>
    private async Task RelayAnswerAsync(HttpContext http, RequestState state, ModelDeployment deployment, ProviderJsonResult json, CatalogSnapshot snapshot, CancellationToken ct)
    {
        var usage = RequestEstimates.OrUnreported(json.Usage, GatewayEndpoints.Info(state.Endpoint), state.Sent);
        state.Answered = usage;
        await outcomes.RecordSuccessAsync(state, deployment.ProviderAccount!);
        if (await guard.GuardAnswerAsync(http, state, snapshot, state.Key!, json.Body, ct) is { } withheld)
        {
            // The provider answered (and is paid); the client gets the refusal instead of the answer.
            ResponseHeaders.SetRouting(http, deployment, state.Fallbacks);
            await GatewayErrors.WriteAsync(http, state.Endpoint, withheld, options.CurrentValue.ErrorDocsUrl);
            await accounting.AccountAsync(state, deployment, usage, withheld.StatusCode, RequestOutcome.Rejected, withheld.Code, snapshot);
            return;
        }

        var cost = CostCalculator.Calculate(usage, deployment.PriceAt(time.GetUtcNow()));
        ResponseHeaders.SetRouting(http, deployment, state.Fallbacks);
        http.Response.Headers[GatewayHeaders.CostUsd] = cost.ToString("0.00000000", CultureInfo.InvariantCulture);
        if (state.Reservation?.RemainingUsd is { } rem)
        {
            ResponseHeaders.SetBudgetRemaining(http, Math.Max(0, rem - cost));
        }

        // The answer goes out first (complete, thanks to Content-Length); accounting then runs off the
        // client's critical path. TrackPending keeps UsageWriter.FlushAsync waiting for it.
        http.Response.StatusCode = json.StatusCode;
        http.Response.ContentType = json.ContentType ?? "application/json";
        http.Response.ContentLength = json.Body.Length;
        ResponseHeaders.SetPassedOn(http, json);
        await http.Response.Body.WriteAsync(json.Body, CancellationToken.None);
        await accounting.AccountAsync(state, deployment, usage, json.StatusCode, RequestOutcome.Success, null, snapshot);
    }

    /// <summary>Passes the provider's events on as they arrive, and accounts what was used when the stream ends, however it ends.</summary>
    private async Task RelayStreamAsync(HttpContext http, RequestState state, ModelDeployment deployment, ProviderStreamResult result, CatalogSnapshot snapshot, CancellationToken ct)
    {
        ResponseHeaders.SetRouting(http, deployment, state.Fallbacks);
        ResponseHeaders.SetPassedOn(http, result);
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        http.Response.StatusCode = 200;
        http.Response.ContentType = "text/event-stream; charset=utf-8";
        http.Response.Headers.CacheControl = "no-cache, no-store";
        http.Response.Headers["X-Accel-Buffering"] = "no";

        var status = 200;
        var outcome = RequestOutcome.Success;
        string? errorCode = null;
        // Reading the stream is provider time: the gateway only relays events as they arrive.
        var streaming = time.GetTimestamp();
        var gaps = new StreamGaps(time);
        // x-fors-stream-cost: 1 asks for the answer's cost at the end of the stream (docs/integrations.md).
        var streamCost = http.Request.Headers[GatewayHeaders.StreamCost] == "1";
        decimal? costUsd = null;
        try
        {
            await http.Response.StartAsync(ct);
            var writer = http.Response.BodyWriter;
            await using var events = result.Events.GetAsyncEnumerator(ct);
            var unflushed = 0; // events written since the last flush, their size, and when the first of them arrived
            var unflushedBytes = 0;
            long burst = 0;
            long idle = 0; // since when the gateway has waited for the provider
            while (true)
            {
                // Events that arrived together leave together: flushed as soon as the next one has to be waited for, so a token
                // never waits for another, and a burst is one write to the client instead of one per event.
#pragma warning disable CA2012 // Consumed once: by Result when it has completed, else by one of the awaits below. AsTask would allocate per event.
                var next = events.MoveNextAsync();
#pragma warning restore CA2012
                bool? more = next.IsCompletedSuccessfully ? next.Result : null;
                if (unflushed > 0 && (more != true || unflushedBytes >= MaxUnflushedBytes))
                {
                    try
                    {
                        await writer.FlushAsync(ct);
                    }
                    catch when (more is null)
                    {
                        await SettleAsync(next);
                        throw;
                    }

                    idle = time.GetTimestamp();
                    gaps.Write(idle - burst, unflushed);
                    unflushed = unflushedBytes = 0;
                    if (state.FirstEventTimestamp == 0)
                    {
                        state.FirstEventTimestamp = idle;
                    }
                }

                if (!(more ?? await next))
                {
                    break;
                }

                var arrived = time.GetTimestamp();
                if (idle != 0)
                {
                    gaps.Upstream(arrived - idle);
                }

                idle = arrived;
                if (unflushed++ == 0)
                {
                    burst = arrived;
                }

                // The cost comment goes before the closing [DONE]: OpenAI-style clients stop reading there.
                var evt = events.Current;
                if (streamCost && evt.IsDone)
                {
                    costUsd = WriteCostComment(writer, deployment, result, state);
                }

                evt.WriteTo(writer);
                unflushedBytes += evt.Utf8.Length;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status = 499;
            outcome = RequestOutcome.ClientCancelled;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException or InvalidDataException)
        {
            // Upstream broke mid-stream (or sent what a translator cannot read); headers are already sent, so no fallback is possible.
            LogStreamBroken(logger, state.RequestId, deployment.ProviderAccount!.Name, ex.GetType().Name);
            status = 502;
            outcome = RequestOutcome.ProviderError;
            errorCode = "stream_interrupted";
        }

        // A stream without [DONE] (Anthropic, Responses) gets the comment after its last event.
        if (streamCost && costUsd is null && outcome == RequestOutcome.Success)
        {
            try
            {
                costUsd = WriteCostComment(http.Response.BodyWriter, deployment, result, state);
                await http.Response.BodyWriter.FlushAsync(ct);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                // The client left after the last event; the usage record still has the cost.
            }
        }

        if (outcome == RequestOutcome.Success && result.Usage.ProviderFailed)
        {
            // The provider's own error event ended the answer; the client has it.
            LogStreamBroken(logger, state.RequestId, deployment.ProviderAccount!.Name, "error_event");
            status = 502;
            outcome = RequestOutcome.ProviderError;
            errorCode = "stream_interrupted";
        }

        state.AddUpstreamTime(time.GetTimestamp() - streaming);
        outcomes.RecordStreamGaps(state, deployment, gaps);
        // The cost in the comment is the one the usage record gets.
        await accounting.AccountAsync(state, deployment, result.Usage.ToTokenUsage(state.Sent.InputTokens, state.Sent.AudioSeconds), status, outcome, errorCode, snapshot,
            costUsd);
    }

    /// <summary>
    /// Waits for a read that was under way when writing to the client failed: an enumerator cannot be disposed before. The failure
    /// is a client that left, which cancels the read too.
    /// </summary>
    private static async Task SettleAsync(ValueTask<bool> read)
    {
        try
        {
            await read;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException or JsonException or InvalidDataException)
        {
            // The caller reports the write that failed.
        }
    }

    /// <summary>
    /// Writes the SSE comment <c>: fors-cost-usd=…</c> with the cost of the usage so far, and returns that cost.
    /// </summary>
    private decimal WriteCostComment(System.IO.Pipelines.PipeWriter writer, ModelDeployment deployment, ProviderStreamResult result, RequestState state)
    {
        var usage = result.Usage.ToTokenUsage(state.Sent.InputTokens, state.Sent.AudioSeconds);
        var cost = decimal.Round(CostCalculator.Calculate(usage, deployment.PriceAt(time.GetUtcNow())), 6);
        var line = string.Create(CultureInfo.InvariantCulture, $": fors-cost-usd={cost:0.000000}\n\n");
        System.Text.EncodingExtensions.GetBytes(System.Text.Encoding.UTF8, line, writer);
        return cost;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Retry jitter, not a security decision.")]
    private static TimeSpan RetryDelay(RetryOptions retry, int retryIndex) =>
        TimeSpan.FromMilliseconds(retry.BaseDelayMs * (1 << retryIndex) * (0.5 + Random.Shared.NextDouble()));

    [LoggerMessage(Level = LogLevel.Information, Message = "Request {RequestId}: retrying provider {Provider} in {DelayMs} ms")]
    private static partial void LogRetrying(ILogger logger, string requestId, string provider, long delayMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId}: stream from {Provider} interrupted ({Error})")]
    private static partial void LogStreamBroken(ILogger logger, string requestId, string provider, string error);
}

using System.Net.WebSockets;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Requests;

namespace Fors.Gateway.Realtime;

/// <summary>One live session with a provider: the rules for its events, what it has used and cost so far, and when it must end.</summary>
internal sealed class RealtimeSession(RequestState state, VirtualKey key, ModelDeployment deployment, ModelPrice? price,
    RealtimeEventPolicy policy, SessionBudget budget, RealtimeOptions settings, TimeProvider time)
{
    private readonly long _started = time.GetTimestamp();

    public RequestState State { get; } = state;
    public VirtualKey Key { get; } = key;
    public ModelDeployment Deployment { get; } = deployment;
    public RealtimeEventPolicy Policy { get; } = policy;
    public SessionBudget Budget { get; } = budget;
    public RealtimeOptions Settings { get; } = settings;

    /// <summary>GDM live transcription speaks the vLLM protocol: 16 kHz audio by default and its own error events.</summary>
    public bool IsVllm => State.Endpoint == GatewayEndpoint.RealtimeGdm;

    public RealtimeMeter Meter { get; } = new(state.Endpoint == GatewayEndpoint.RealtimeGdm ? 32_000 : RealtimeMeter.DefaultBytesPerSecond);

    /// <summary>The session's usage: audio duration is the session's; an input transcription model only adds its tokens (and its own price).</summary>
    public TokenUsage Usage
    {
        get
        {
            var (usage, transcriptions) = Meter.Snapshot();
            foreach (var (_, transcription) in transcriptions)
            {
                usage += transcription with { AudioSeconds = 0 };
            }

            return usage;
        }
    }

    /// <summary>Cost so far in USD: the session model at its price, plus every separately chosen input transcription model at its own.</summary>
    public decimal CostUsd
    {
        get
        {
            var (session, transcriptions) = Meter.Snapshot();
            var now = time.GetUtcNow();
            return CostCalculator.Calculate(session, price) + transcriptions.Sum(t => CostCalculator.Calculate(t.Value, t.Key.PriceAt(now)));
        }
    }

    /// <summary>The periodic check: a stop when the session has reached its longest time or a budget has no room for more.</summary>
    public async Task<RealtimeStop?> CheckAsync(CancellationToken ct) =>
        time.GetElapsedTime(_started) >= TimeSpan.FromMinutes(Settings.MaxSessionMinutes)
            ? new RealtimeStop(RealtimeEndReason.TimeLimit, GatewayError.SessionTimeLimit(Settings.MaxSessionMinutes), WebSocketCloseStatus.NormalClosure)
            : await Budget.TopUpAsync(CostUsd, ct);
}

/// <summary>How a session's end is recorded.</summary>
internal readonly record struct SessionEnd(int Status, RequestOutcome Outcome, string? ErrorCode)
{
    public static SessionEnd Of(RealtimeEndReason reason) => reason switch
    {
        RealtimeEndReason.ClientLost => new(499, RequestOutcome.ClientCancelled, null),
        RealtimeEndReason.ProviderFailed => new(502, RequestOutcome.ProviderError, "stream_interrupted"),
        RealtimeEndReason.BudgetExceeded => new(402, RequestOutcome.BudgetExceeded, GatewayErrorCodes.BudgetExceeded),
        RealtimeEndReason.TimeLimit => new(200, RequestOutcome.Success, "session_time_limit"),
        RealtimeEndReason.Shutdown => new(200, RequestOutcome.Success, "gateway_shutting_down"),
        _ => new(200, RequestOutcome.Success, null),
    };
}

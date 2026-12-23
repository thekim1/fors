using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.ContentGuard;
using Fors.Domain.Entities;
using Fors.Domain.Requests;
using Fors.Domain.Usage;
using Fors.Gateway.Budgets;

namespace Fors.Gateway.Requests;

/// <summary>What a budget reservation is made for; <paramref name="Residencies"/> is null when no token quota needs it.</summary>
internal readonly record struct BudgetEstimate(decimal Usd, long Tokens, HashSet<DataResidency>? Residencies);

/// <summary>
/// The usage of a request before, or without, the provider's own figures. Every estimate is made here, from the endpoint's
/// <see cref="UsageEstimate"/>: what was sent (<see cref="Sent"/>, charged when the client leaves before the answer), what the
/// answer may add to it (<see cref="Expected"/>, for the budget), and what an answer without usage is charged
/// (<see cref="OrUnreported"/>).
/// </summary>
internal static class RequestEstimates
{
    /// <summary>The most steps a forecast request may ask for; GDM bills output tokens per step (1–1024).</summary>
    private const long MaxForecastSteps = 1024;

    /// <summary>What the request sends to a provider and asks it for, without the tokens of an answer.</summary>
    public static TokenUsage Sent(GatewayEndpointInfo info, RequestBody request, AttachmentScan attachments, GatewayOptions options)
    {
        // A free endpoint (token counting) counts no tokens, not even estimated ones (rate limit, a cancelled request).
        if (info.IsFree)
        {
            return default;
        }

        if (info.Estimate == UsageEstimate.AudioLength && request.Upload is { Files: [var audio, ..] })
        {
            // From the file's playing time: both the per-minute and the per-token way of pricing speech models.
            var transcription = CostCalculator.EstimateTranscription(AudioDuration.Estimate(audio.Data.Span));
            return new TokenUsage(transcription.InputTokens, 0, 0, transcription.AudioSeconds);
        }

        var sent = new TokenUsage(CostCalculator.EstimateInputTokens(request.Length, attachments), 0, 0);
        return info.Estimate switch
        {
            // The provider's duration, when the answer has one, replaces it.
            UsageEstimate.SpeechLength => sent with { AudioSeconds = CostCalculator.EstimateSpeech((int)Math.Min(int.MaxValue, request.Length)).AudioSeconds },
            UsageEstimate.Pages => sent with { Pages = options.DocumentPageEstimate },
            UsageEstimate.Pictures => sent with
            {
                Images = RequestRewriter.RequestedImageCount(request.Body),
                Megapixels = CostCalculator.ImageMegapixels(request.Body),
            },
            _ => sent,
        };
    }

    /// <summary>Adds a request policy's system prompt to what is sent (nothing for a free endpoint).</summary>
    public static TokenUsage WithPolicyPrompt(TokenUsage sent, GatewayEndpointInfo info, int promptCharacters) =>
        promptCharacters > 0 && !info.IsFree ? sent with { InputTokens = sent.InputTokens + CostCalculator.EstimateTokens(promptCharacters) } : sent;

    /// <summary>
    /// What the whole request is expected to use: <paramref name="sent"/>, and the output tokens or pictures asked for in
    /// <paramref name="counts"/> (the body, or <see cref="RequestPolicies.Preview"/>'s counts as the policy will leave them).
    /// </summary>
    public static TokenUsage Expected(GatewayEndpointInfo info, TokenUsage sent, JsonObject counts, GatewayOptions options) => info.Estimate switch
    {
        UsageEstimate.Nothing => default,
        UsageEstimate.AudioLength => CostCalculator.EstimateTranscription(sent.AudioSeconds),
        UsageEstimate.Pictures => CostCalculator.EstimateImages(sent.InputTokens, RequestRewriter.RequestedImageCount(counts), CostCalculator.ImageMegapixels(counts)),
        UsageEstimate.Pages => CostCalculator.EstimatePages(sent.Pages),
        UsageEstimate.SpeechLength => CostCalculator.EstimateSpeech((int)Math.Min(int.MaxValue, sent.InputTokens * 4)),
        UsageEstimate.ForecastSteps when counts["predictionLength"] is JsonValue horizon && horizon.TryGetValue<long>(out var steps) && steps > 0 =>
            new TokenUsage(sent.InputTokens, 0, Math.Min(steps, MaxForecastSteps)),
        _ => new TokenUsage(sent.InputTokens, 0,
            info.HasOutputTokens ? RequestRewriter.RequestedMaxOutputTokens(counts) ?? options.DefaultOutputTokenEstimate : 0),
    };

    /// <summary>
    /// <paramref name="expected"/> at the most expensive of <paramref name="targets"/>, in USD and in tokens, and the targets'
    /// residencies when a token quota needs them (nothing extra is computed otherwise).
    /// </summary>
    public static BudgetEstimate ForBudget(IReadOnlyList<RouteTarget> targets, TokenUsage expected, IReadOnlyList<Budget> applicable, DateTimeOffset now) => new(
        targets.Max(t => CostCalculator.Calculate(expected, t.ModelDeployment!.PriceAt(now))),
        expected.InputTokens + expected.OutputTokens,
        BudgetService.HasTokenQuota(applicable) ? [.. targets.Select(t => t.ModelDeployment!.ProviderAccount!.Residency)] : null);

    /// <summary>
    /// The tokens a model's context window is compared with; 0 when it is not (<see cref="ContextCheck"/>).
    /// </summary>
    public static long ContextTokens(GatewayEndpointInfo info, TokenUsage sent, JsonObject body) => info.Context switch
    {
        ContextCheck.None => 0,
        ContextCheck.LongestInput => CostCalculator.EstimateLongestInputTokens(body["input"]) ?? sent.InputTokens,
        _ => sent.InputTokens,
    };

    /// <summary>
    /// The usage a complete answer reported. When it reported none and the endpoint says so
    /// (<see cref="GatewayEndpointInfo.EstimatesUnreportedUsage"/>), what was sent is charged instead of nothing: the size of a
    /// rerank request billed per search, or the page estimate of a document conversion.
    /// </summary>
    public static TokenUsage OrUnreported(TokenUsage reported, GatewayEndpointInfo info, TokenUsage sent) =>
        !info.EstimatesUnreportedUsage || reported != default ? reported
        : info.Estimate == UsageEstimate.Pages ? CostCalculator.EstimatePages(sent.Pages)
        : sent;
}

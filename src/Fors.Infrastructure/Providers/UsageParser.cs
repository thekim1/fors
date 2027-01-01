using System.Text.Json.Nodes;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers;

public sealed class UsageAccumulator
{
    public long InputTokens { get; set; }
    public long CachedInputTokens { get; set; }
    public long OutputTokens { get; set; }

    /// <summary>Part of <see cref="InputTokens"/> written to the prompt cache (Anthropic).</summary>
    public long CacheWriteInputTokens { get; set; }

    /// <summary>Seconds of audio, when a speech-to-text provider reports usage by duration.</summary>
    public decimal AudioSeconds { get; set; }

    /// <summary>Audio part of <see cref="InputTokens"/> (gpt-4o-transcribe, audio-capable chat models).</summary>
    public long AudioInputTokens { get; set; }

    /// <summary>Audio part of <see cref="OutputTokens"/>.</summary>
    public long AudioOutputTokens { get; set; }

    /// <summary>Part of <see cref="OutputTokens"/> the model used to reason (never its text).</summary>
    public long ReasoningTokens { get; set; }

    /// <summary>Document pages, when a document-conversion provider reports usage by page.</summary>
    public long Pages { get; set; }

    public bool Reported { get; set; }

    /// <summary>The provider sent an error in the middle of the stream (it has been passed on to the client).</summary>
    public bool ProviderFailed { get; set; }

    /// <summary>Characters of streamed output, used to estimate tokens if the provider never reports usage.</summary>
    public long OutputCharacters { get; set; }

    /// <summary>The reported usage, or estimates for what was not reported (audio length comes from the uploaded file).</summary>
    public TokenUsage ToTokenUsage(long estimatedInputTokens, decimal estimatedAudioSeconds = 0) => Reported
        ? new TokenUsage(InputTokens, CachedInputTokens, OutputTokens, AudioSeconds > 0 ? AudioSeconds : estimatedAudioSeconds, AudioInputTokens, AudioOutputTokens,
            CacheWriteInputTokens: CacheWriteInputTokens, Pages: Pages, ReasoningTokens: ReasoningTokens)
        : new TokenUsage(estimatedInputTokens, 0, OutputCharacters == 0 ? 0 : CostCalculator.EstimateTokens((int)Math.Min(int.MaxValue, OutputCharacters)), estimatedAudioSeconds);
}

/// <summary>Extracts usage from provider responses (OpenAI chat/embeddings/responses/transcriptions and Anthropic formats).</summary>
public static class UsageParser
{
    public static bool TryRead(JsonNode? usage, out TokenUsage result)
    {
        result = default;
        if (usage is not JsonObject u)
        {
            return false;
        }

        // Speech to text billed by duration: {"type":"duration","seconds":12.5} (whisper-1, vLLM)
        if (u["seconds"] is JsonValue seconds && seconds.TryGetValue<decimal>(out var s))
        {
            result = new TokenUsage(0, 0, 0, Math.Max(s, 0));
            return true;
        }

        // Document conversion billed by page (GDM): {"pages":12,"unit":"pages"}
        if (u["pages"] is JsonValue pages && pages.TryGetValue<long>(out var pageCount))
        {
            result = new TokenUsage(0, 0, 0, Pages: Math.Max(pageCount, 0));
            return true;
        }

        // OpenAI chat / embeddings
        if (u["prompt_tokens"] is not null)
        {
            var details = u["prompt_tokens_details"];
            var prompt = Long(u["prompt_tokens"]);
            var completion = Long(u["completion_tokens"]);

            // Google and xAI count what the model used to reason in the total only. It is output, and they bill it as such.
            var uncounted = Math.Max(0, Long(u["total_tokens"]) - prompt - completion);
            result = new TokenUsage(prompt, Long(details?["cached_tokens"]), completion + uncounted,
                AudioInputTokens: Long(details?["audio_tokens"]), AudioOutputTokens: Long(u["completion_tokens_details"]?["audio_tokens"]),
                ReasoningTokens: Math.Max(uncounted, Reasoning(u["completion_tokens_details"] as JsonObject ?? u))); // GDM: top level, details null
            return true;
        }

        // Anthropic (input excludes cache reads/writes)
        if (u["cache_read_input_tokens"] is not null || u["cache_creation_input_tokens"] is not null)
        {
            var cacheRead = Long(u["cache_read_input_tokens"]);
            var cacheWrite = Long(u["cache_creation_input_tokens"]);
            var input = Long(u["input_tokens"]) + cacheRead + cacheWrite;
            result = new TokenUsage(input, cacheRead, Long(u["output_tokens"]), CacheWriteInputTokens: cacheWrite,
                ReasoningTokens: Reasoning(u["output_tokens_details"]));
            return true;
        }

        // OpenAI Responses API / Anthropic without cache fields / Realtime and gpt-4o-transcribe (input_token_details)
        if (u["input_tokens"] is not null || u["output_tokens"] is not null)
        {
            var details = u["input_tokens_details"] ?? u["input_token_details"];
            var outputDetails = u["output_tokens_details"] ?? u["output_token_details"];
            result = new TokenUsage(Long(u["input_tokens"]), Long(details?["cached_tokens"]), Long(u["output_tokens"]),
                AudioInputTokens: Long(details?["audio_tokens"]), AudioOutputTokens: Long(outputDetails?["audio_tokens"]),
                ReasoningTokens: Reasoning(outputDetails));
            return true;
        }

        // Rerank servers (vLLM, Jina): only a total. A reranker generates nothing, so it is all input.
        if (u["total_tokens"] is not null)
        {
            result = new TokenUsage(Long(u["total_tokens"]), 0, 0);
            return true;
        }

        return false;
    }

    public static void Apply(UsageAccumulator acc, TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(acc);
        acc.InputTokens = usage.InputTokens;
        acc.CachedInputTokens = usage.CachedInputTokens;
        acc.CacheWriteInputTokens = usage.CacheWriteInputTokens;
        acc.OutputTokens = usage.OutputTokens;
        acc.AudioSeconds = usage.AudioSeconds;
        acc.AudioInputTokens = usage.AudioInputTokens;
        acc.AudioOutputTokens = usage.AudioOutputTokens;
        acc.Pages = usage.Pages;
        acc.ReasoningTokens = usage.ReasoningTokens;
        acc.Reported = true;
    }

    /// <summary>
    /// The usage of a <c>message_delta</c> event. Its counts are those of the whole message so far, not additions, and the last event has the final
    /// ones. Input and cache counts are only there (and not null) when they have grown since <c>message_start</c>, as with tools that Anthropic runs; a
    /// server that sends 0 for them has not taken tokens back.
    /// </summary>
    public static void ApplyAnthropicDelta(UsageAccumulator acc, JsonNode? usage)
    {
        ArgumentNullException.ThrowIfNull(acc);
        if (usage is not JsonObject u)
        {
            return;
        }

        var uncached = Math.Max(acc.InputTokens - acc.CachedInputTokens - acc.CacheWriteInputTokens, Long(u["input_tokens"]));
        acc.CachedInputTokens = Math.Max(acc.CachedInputTokens, Long(u["cache_read_input_tokens"]));
        acc.CacheWriteInputTokens = Math.Max(acc.CacheWriteInputTokens, Long(u["cache_creation_input_tokens"]));
        acc.InputTokens = uncached + acc.CachedInputTokens + acc.CacheWriteInputTokens;
        if (u["output_tokens"] is { } output)
        {
            acc.OutputTokens = Long(output);
            acc.Reported = true;
        }

        if (u["output_tokens_details"] is JsonObject details)
        {
            acc.ReasoningTokens = Reasoning(details);
        }
    }

    /// <summary>The reasoning part of the output: OpenAI's <c>reasoning_tokens</c> or Anthropic's <c>thinking_tokens</c>.</summary>
    internal static long Reasoning(JsonNode? outputDetails) =>
        outputDetails is JsonObject d ? Long(d["reasoning_tokens"] ?? d["thinking_tokens"]) : 0;

    internal static long Long(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
}

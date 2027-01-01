using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Fors.Domain.Providers;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// The parameters that a key's or team's request policy added to a client's own Messages request. What the client sent goes on as it is, but a
/// policy is written once for every model of the key, and mostly in the words of Chat Completions. What Claude does not take of it is left out: the
/// client did not ask for it and could not help the refusal.
/// </summary>
internal static class MessagesPolicyParameters
{
    /// <summary>Parameters that the Messages API does not have: OpenAI's, and the usual ones of the servers that run open models.</summary>
    private static readonly FrozenSet<string> OnlyInChatCompletions = FrozenSet.Create(StringComparer.Ordinal,
        "audio", "frequency_penalty", "function_call", "functions", "logit_bias", "logprobs", "modalities", "moderation", "n", "parallel_tool_calls", "prediction", "presence_penalty",
        "prompt_cache_key", "prompt_cache_options", "prompt_cache_retention", "reasoning_effort", "response_format", "safety_identifier", "seed", "stop", "top_logprobs", "user", "verbosity",
        "chat_template_kwargs", "extra_body", "min_p", "repetition_penalty");

    /// <summary>
    /// Those of <paramref name="written"/>, the names that the policy set in <paramref name="body"/>, that the model does not take in the API version
    /// <paramref name="version"/> (null for the usual one). Null when it takes them all.
    /// </summary>
    public static IReadOnlySet<string>? NotTaken(JsonObject body, IReadOnlySet<string>? written, string modelName, string? version = null)
    {
        if (written is not { Count: > 0 } || ClaudeModel.Of(modelName) is not { IsClaude: true } model)
        {
            return null;
        }

        var thinking = (body["thinking"] as JsonObject)?["type"];
        // Up to Claude 4.6, a temperature cannot be set together with top_p, or while the model thinks.
        var takesSampling = model.TakesSampling && version != AnthropicProtocol.VersionWithoutSampling && (thinking is null || ChatContent.IsText(thinking, "disabled"));
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in written)
        {
            var taken = name switch
            {
                "temperature" => takesSampling && !IsAboveOne(body[name]) && (body["top_p"] is null || written.Contains("top_p")),
                "top_p" => takesSampling && body["temperature"] is null,
                "top_k" => takesSampling,
                "thinking" => model.CanStopThinking || !ChatContent.IsText(thinking, "disabled"),
                "metadata" => body[name] is JsonObject { Count: 1 } metadata && metadata.ContainsKey("user_id"),
                "service_tier" => ChatContent.IsText(body[name], "auto") || ChatContent.IsText(body[name], "standard_only"),
                _ => !OnlyInChatCompletions.Contains(name),
            };
            if (!taken)
            {
                result.Add(name);
            }
        }

        return result.Count > 0 ? result : null;
    }

    /// <summary>
    /// The policy's <c>reasoning_effort</c> as the Messages API has it: the client's <c>output_config</c> with the closest effort that the model has. Null when the
    /// policy sets none, or the model has no such setting.
    /// </summary>
    public static JsonObject? Effort(JsonObject body, IReadOnlySet<string>? written, string modelName)
    {
        if (written?.Contains("reasoning_effort") != true || body["reasoning_effort"] is not JsonValue value || !value.TryGetValue<string>(out var asked)
            || ClaudeModel.Of(modelName).Effort(asked) is not { } effort)
        {
            return null;
        }

        // Claude 5 takes the two highest levels only while it thinks, which the client may have turned off.
        var thinking = (body["thinking"] as JsonObject)?["type"];
        var off = ChatContent.IsText(thinking, "disabled") || ChatContent.IsText(thinking, "between_tools");
        var config = (body["output_config"] as JsonObject)?.DeepClone().AsObject() ?? [];
        config["effort"] = off && effort is "xhigh" or "max" ? "high" : effort;
        return new JsonObject { ["output_config"] = config };
    }

    /// <summary>OpenAI's temperatures go up to 2. Claude's go up to 1, which is also what it has without one.</summary>
    private static bool IsAboveOne(JsonNode? temperature) => temperature is JsonValue value && value.TryGetValue<double>(out var number) && number > 1;
}

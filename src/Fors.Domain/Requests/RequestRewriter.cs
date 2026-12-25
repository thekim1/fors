using System.Text.Json.Nodes;
using Fors.Domain.Providers;

namespace Fors.Domain.Requests;

/// <summary>
/// Adapts a client request body for a specific model deployment. The body is treated as an opaque
/// <see cref="JsonObject"/>: only the fields listed here are touched, everything else (new parameters
/// of future model families, tools, reasoning options…) passes through unchanged.
/// </summary>
public static class RequestRewriter
{
    private static readonly string[] ReasoningUnsupported = ["temperature", "top_p", "presence_penalty", "frequency_penalty", "logprobs", "top_logprobs", "logit_bias"];

    /// <summary>Whether OpenAI's reasoning models refuse a request that sets the parameter.</summary>
    public static bool IsRefusedByReasoningModels(string name) => ReasoningUnsupported.Contains(name);

    /// <summary>
    /// Every field an attempt may change: those of <see cref="Apply"/>, and the document quality, which the gateway decides for GDM.
    /// </summary>
    private static readonly string[] Rewritten =
        ["model", "max_tokens", "max_completion_tokens", "stream_options", GdmDocumentQuality.Field, .. ReasoningUnsupported];

    /// <summary>
    /// The fields an attempt may change, as they are now, so that the next candidate starts from what the client sent.
    /// </summary>
    public static RewrittenFields Save(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var values = new (bool Present, JsonNode? Value)[Rewritten.Length];
        for (var i = 0; i < Rewritten.Length; i++)
        {
            var present = body.TryGetPropertyValue(Rewritten[i], out var value);
            values[i] = (present, value?.DeepClone());
        }

        return new RewrittenFields(Rewritten, values);
    }

    /// <param name="ignored">Gets the names of the client's parameters that the model does not have and that are left out.</param>
    public static void Apply(JsonObject body, GatewayEndpoint endpoint, string upstreamModel, ParameterProfile profile, bool streaming, ISet<string>? ignored = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        body["model"] = upstreamModel;

        if (endpoint == GatewayEndpoint.ChatCompletions)
        {
            if (profile == ParameterProfile.OpenAIReasoning)
            {
                if (body["max_tokens"] is { } maxTokens && body["max_completion_tokens"] is null)
                {
                    body.Remove("max_tokens");
                    body["max_completion_tokens"] = maxTokens.DeepClone();
                }

                foreach (var p in ReasoningUnsupported)
                {
                    if (body[p] is { } value && !ChatParameters.IsDefault(p, value))
                    {
                        ignored?.Add(p);
                    }

                    body.Remove(p);
                }
            }

            // Ask OpenAI-compatible providers to include token usage in the final stream chunk so
            // streamed requests can be billed exactly.
            if (streaming)
            {
                var options = body["stream_options"] as JsonObject ?? [];
                options["include_usage"] = true;
                body["stream_options"] = options;
            }
        }
    }

    /// <summary>Upper bound of output tokens requested by the client, if any.</summary>
    public static long? RequestedMaxOutputTokens(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        foreach (var name in (string[])["max_completion_tokens", "max_tokens", "max_output_tokens"])
        {
            if (body[name] is JsonValue v && v.TryGetValue<long>(out var n) && n > 0)
            {
                return n;
            }
        }

        return null;
    }

    /// <summary>Largest <c>n</c> taken into account for the budget estimate of an image request.</summary>
    public const int MaxEstimatedImages = 100;

    /// <summary>
    /// Pictures the client asked for (<c>n</c>, default 1). Multipart forms carry it as a string, JSON bodies as a number.
    /// Clamped to 1..<see cref="MaxEstimatedImages"/>: the provider refuses what it cannot make.
    /// </summary>
    public static int RequestedImageCount(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var n = body["n"] is JsonValue v && (v.TryGetValue<int>(out var number) || (v.TryGetValue<string>(out var text) && int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number)))
            ? number
            : 1;
        return Math.Clamp(n, 1, MaxEstimatedImages);
    }

    public static bool IsStreaming(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body["stream"] is JsonValue v && v.TryGetValue<bool>(out var s) && s;
    }
}

/// <summary>What the client sent in the fields <see cref="RequestRewriter.Apply"/> may change.</summary>
public sealed class RewrittenFields
{
    private readonly string[] _names;
    private readonly (bool Present, JsonNode? Value)[] _values;

    internal RewrittenFields(string[] names, (bool Present, JsonNode? Value)[] values)
    {
        _names = names;
        _values = values;
    }

    /// <summary>Puts the fields back in <paramref name="body"/>. Once only: the body takes over the values.</summary>
    public void Restore(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        for (var i = 0; i < _names.Length; i++)
        {
            if (_values[i].Present)
            {
                body[_names[i]] = _values[i].Value;
            }
            else
            {
                body.Remove(_names[i]);
            }
        }
    }
}

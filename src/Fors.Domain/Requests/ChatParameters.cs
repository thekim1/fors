using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Domain.Requests;

/// <summary>What the parameters of Chat Completions do when they are left out.</summary>
public static class ChatParameters
{
    /// <summary>
    /// Whether the parameter <paramref name="name"/> has the value it has when it is left out, so that a model without it answers the same. Clients
    /// often write these out.
    /// </summary>
    public static bool IsDefault(string name, JsonNode value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return name switch
        {
            "n" or "temperature" or "top_p" => IsNumber(value, 1),
            "frequency_penalty" or "presence_penalty" or "top_logprobs" => IsNumber(value, 0),
            "logprobs" => value.GetValueKind() == JsonValueKind.False,
            "logit_bias" => value is JsonObject { Count: 0 },
            "functions" => value is JsonArray { Count: 0 },
            "modalities" => value is JsonArray { Count: 1 } modalities && IsText(modalities[0], "text"),
            "verbosity" => IsText(value, "medium"),
            _ => false,
        };
    }

    private static bool IsNumber(JsonNode value, double expected) =>
        value.GetValueKind() == JsonValueKind.Number && value.AsValue().TryGetValue<double>(out var number) && number == expected;

    private static bool IsText(JsonNode? node, string expected) => node is JsonValue value && value.TryGetValue<string>(out var text) && text == expected;
}

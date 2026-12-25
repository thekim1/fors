using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Errors a provider sends as an event of a stream it already answered with 200. <see cref="Read"/> turns one into the failure
/// the same error would be as an HTTP status, so fallback, circuit and pause treat both alike.
/// </summary>
internal static class StreamErrors
{
    // Anthropic: https://docs.anthropic.com/en/api/errors. The others are OpenAI's and vLLM's codes and types.
    private static readonly Dictionary<string, int> Statuses = new(StringComparer.Ordinal)
    {
        ["invalid_request_error"] = 400, ["BadRequestError"] = 400, ["context_length_exceeded"] = 400, ["invalid_prompt"] = 400, ["content_policy_violation"] = 400,
        ["authentication_error"] = 401, ["invalid_api_key"] = 401,
        ["billing_error"] = 402,
        ["permission_error"] = 403,
        ["not_found_error"] = 404, ["model_not_found"] = 404,
        ["request_too_large"] = 413,
        ["rate_limit_error"] = 429, ["rate_limit_exceeded"] = 429, ["insufficient_quota"] = 429,
        ["api_error"] = 500, ["server_error"] = 500,
        ["timeout_error"] = 504,
        ["overloaded_error"] = 529,
    };

    /// <summary>
    /// The failure an event reports, or null. Runs for every event of every stream: named events are told by their name, the
    /// others by one search for the word as a JSON string (inside an answer's text its quotes are escaped); only a hit is parsed.
    /// </summary>
    public static ProviderFailure? Read(SseEvent evt) => evt.EventName switch
    {
        null => evt.Utf8.Span.IndexOf("\"error\""u8) >= 0 ? Parse(evt.Utf8) : null,
        "error" or "response.failed" => Parse(evt.Utf8) ?? ProviderFailure.FromStatus(502),
        _ => null,
    };

    private static ProviderFailure? Parse(ReadOnlyMemory<byte> data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                root = root[0]; // Google: [{"error":{…}}]
            }

            if (root.ValueKind != JsonValueKind.Object || Error(root) is not { } error)
            {
                return null;
            }

            var body = error.ValueKind == JsonValueKind.String
                ? new JsonObject { ["error"] = new JsonObject { ["message"] = error.GetString() } }.ToJsonString()
                : $$"""{"error":{{error.GetRawText()}}}""";
            return ProviderFailure.FromStatus(Status(error), body, "application/json");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // not JSON, or a string that is not valid UTF-16
        {
            return null;
        }
    }

    private static JsonElement? Error(JsonElement root)
    {
        // {"error":{…}} (OpenAI, Anthropic, vLLM); {"type":"response.failed","response":{"error":{…}}} and
        // {"type":"error","code":…,"message":…} (Responses API); {"object":"error","message":…} (older vLLM).
        if (IsError(root, "error", out var nested) || root.TryGetProperty("response", out var response) && IsError(response, "error", out nested))
        {
            return nested;
        }

        return Is(root, "type") || Is(root, "object") ? root : null;

        static bool Is(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.ValueEquals("error"u8);
    }

    private static bool IsError(JsonElement parent, string name, out JsonElement error)
    {
        error = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out error) && error.ValueKind is JsonValueKind.Object or JsonValueKind.String;
    }

    /// <summary>The HTTP status the error's code or type stands for; 502 when neither says.</summary>
    private static int Status(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object)
        {
            return 502;
        }

        foreach (var name in (ReadOnlySpan<string>)["code", "type"]) // the code is the more exact of the two
        {
            if (!error.TryGetProperty(name, out var value))
            {
                continue;
            }

            var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : string.Empty;
            if (Statuses.TryGetValue(text, out var status) || int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out status) && status is >= 400 and <= 599)
            {
                return status;
            }
        }

        return 502;
    }
}

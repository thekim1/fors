using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// Google's errors, <c>{"error":{"code":400,"message":…,"status":"INVALID_ARGUMENT","details":[{"reason":…}]}}</c>, which the
/// OpenAI-compatible endpoints wrap in an array. They become the shape every other provider answers in, with a cause: the Gemini
/// API answers a wrong key with the status of a wrong request. An error that is already in Anthropic's shape (Claude on Vertex
/// AI) stays as it is.
/// </summary>
internal static class GoogleErrors
{
    private static readonly HashSet<string> CredentialReasons = new(StringComparer.Ordinal)
    {
        "API_KEY_INVALID", "API_KEY_EXPIRED", "ACCESS_TOKEN_EXPIRED", "ACCESS_TOKEN_TYPE_UNSUPPORTED", "ACCOUNT_STATE_INVALID", "CREDENTIALS_MISSING",
    };

    /// <summary>The whole message of a refused key: the OpenAI-compatible endpoint of the Gemini API gives no reason with it.</summary>
    private static readonly HashSet<string> CredentialMessages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Please pass a valid API key", "API key not valid. Please pass a valid API key.", "API key expired. Please renew the API key.",
        "Missing or invalid Authorization header.", "Your API key was reported as leaked. Please use another API key.",
    };

    /// <summary>The failure of an HTTP error, with the body in OpenAI's shape.</summary>
    public static ProviderFailure Failure(int status, string? body, TimeSpan? retryAfter)
    {
        if (Read(body) is not { } error)
        {
            return ProviderFailure.FromStatus(status, body, "application/json", retryAfter);
        }

        var cause = Cause(status, error);
        var type = cause switch
        {
            ProviderFailureCause.CredentialRejected => "authentication_error",
            ProviderFailureCause.AccessDenied => "permission_error",
            ProviderFailureCause.ModelNotFound => "not_found_error",
            ProviderFailureCause.RateLimited => "rate_limit_error",
            _ => status >= 500 ? "api_error" : "invalid_request_error",
        };
        var normalised = new JsonObject { ["error"] = new JsonObject { ["type"] = type, ["code"] = error.Status, ["message"] = error.Message } };
        return new ProviderFailure(status, cause, cause == ProviderFailureCause.OutOfCredit ? "out_of_credit" : $"http_{status}", normalised.ToJsonString(), "application/json", retryAfter);
    }

    private static ProviderFailureCause Cause(int status, in GoogleError error)
    {
        if (error.Reason is not null && CredentialReasons.Contains(error.Reason) || error.Message is not null && CredentialMessages.Contains(error.Message.Trim()))
        {
            return ProviderFailureCause.CredentialRejected;
        }

        if (error.Reason == "BILLING_DISABLED")
        {
            return ProviderFailureCause.OutOfCredit;
        }

        // The account cannot use the API as it is set up (a country without the free tier, say): not something the client's request can change.
        return status == 400 && error.Status == "FAILED_PRECONDITION" ? ProviderFailureCause.AccessDenied : ProviderFailureCauses.Of(status, null);
    }

    /// <summary>Google's error; null for a body in another shape.</summary>
    private static GoogleError? Read(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                root = root[0];
            }

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object || error.TryGetProperty("type", out _))
            {
                return null;
            }

            return new GoogleError(Text(error, "status"), Reason(error), Text(error, "message"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // not JSON, or a string that is not valid UTF-16
        {
            return null;
        }
    }

    /// <summary>The first <c>reason</c> among the details.</summary>
    private static string? Reason(JsonElement error)
    {
        if (!error.TryGetProperty("details", out var details) || details.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var detail in details.EnumerateArray())
        {
            if (detail.ValueKind == JsonValueKind.Object && Text(detail, "reason") is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? Text(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private readonly record struct GoogleError(string? Status, string? Reason, string? Message);
}

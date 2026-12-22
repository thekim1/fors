using System.Text.Json;
using Fors.Domain;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// What an upstream HTTP error means. The status decides most of it; the error's own code and type decide where providers
/// disagree (an empty account is 402, 429 or 400). A provider may quote the request in its message, so text a client can
/// influence must never pause a provider: codes and types are compared whole, and a message only by how it begins.
/// </summary>
public static class ProviderFailureCauses
{
    private const int MaxBodyLength = 64 * 1024;

    private static readonly HashSet<string> OutOfCreditCodes = new(StringComparer.Ordinal)
    {
        "insufficient_quota", "billing_hard_limit_reached", "billing_not_active", "billing_error",
    };

    // Anthropic answers these with 400 and the type of any invalid request.
    private static readonly string[] OutOfCreditMessages = ["Your credit balance is too low", "You have reached your specified API usage limits"];

    private static readonly HashSet<string> CredentialCodes = new(StringComparer.Ordinal) { "invalid_api_key", "authentication_error" };

    // The credential is accepted but restricted: other models and endpoints may work with it, so the provider is not paused.
    private static readonly HashSet<string> RestrictedCodes = new(StringComparer.Ordinal) { "missing_scope", "PermissionDenied" };
    private const string RestrictedMessage = "You have insufficient permissions";

    public static ProviderFailureCause Of(int status, string? body)
    {
        var (code, type, message) = status is 400 or 401 or 403 or 429 ? Read(body) : default;
        if (status == 402 || Is(OutOfCreditCodes, code, type) || OutOfCreditMessages.Any(m => StartsWith(message, m)))
        {
            return ProviderFailureCause.OutOfCredit;
        }

        return status switch
        {
            401 when Is(RestrictedCodes, code, type) || StartsWith(message, RestrictedMessage) => ProviderFailureCause.AccessDenied,
            401 => ProviderFailureCause.CredentialRejected,
            400 or 403 when Is(CredentialCodes, code, type) => ProviderFailureCause.CredentialRejected,
            403 => ProviderFailureCause.AccessDenied,
            404 => ProviderFailureCause.ModelNotFound,
            408 => ProviderFailureCause.Timeout,
            429 => ProviderFailureCause.RateLimited,
            409 or >= 500 => ProviderFailureCause.ServerError,
            _ => ProviderFailureCause.RequestRejected,
        };
    }

    private static bool Is(HashSet<string> known, string? code, string? type) => (code is not null && known.Contains(code)) || (type is not null && known.Contains(type));

    private static bool StartsWith(string? message, string start) => message is not null && message.StartsWith(start, StringComparison.OrdinalIgnoreCase);

    private static (string? Code, string? Type, string? Message) Read(string? body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Length > MaxBodyLength)
        {
            return default;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return default;
            }

            // OpenAI and Anthropic nest the error; some on-premises servers put the fields at the top.
            var error = root.TryGetProperty("error", out var nested) && nested.ValueKind == JsonValueKind.Object ? nested : root;
            return (Text(error, "code"), Text(error, "type"), Text(error, "message"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // not JSON, or a string that is not valid UTF-16
        {
            return default;
        }
    }

    private static string? Text(JsonElement error, string name) =>
        error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

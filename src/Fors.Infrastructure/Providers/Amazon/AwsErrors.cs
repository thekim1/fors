using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// Amazon Bedrock's errors. Its own APIs name the exception in a header and put only a message in the body; the OpenAI-compatible
/// and Anthropic-compatible paths nest the error as those APIs do. Both become the shape every other provider answers in, with a
/// cause: AWS answers 403 for a wrong key as well as for a missing permission, and 400 for a wrong model id as well as for a
/// wrong request.
/// </summary>
internal static class AwsErrors
{
    public const string DefaultMessage = "Amazon Bedrock could not complete the request.";

    /// <summary><c>ValidationException:http://internal.amazon.com/coral/…</c></summary>
    public const string ErrorTypeHeader = "x-amzn-errortype";

    private static readonly HashSet<string> CredentialExceptions = new(StringComparer.Ordinal)
    {
        "UnrecognizedClientException", "InvalidSignatureException", "SignatureDoesNotMatch", "ExpiredTokenException", "ExpiredToken",
        "IncompleteSignatureException", "IncompleteSignature", "InvalidClientTokenId", "MissingAuthenticationTokenException", "MissingAuthenticationToken",
    };

    /// <summary>How the message begins when a Bedrock API key is refused: the exception is that of a missing permission.</summary>
    private static readonly string[] CredentialMessages =
        ["Invalid API Key format", "Authentication failed", "The security token included in the request is"];

    /// <summary>
    /// How the message begins when the model id in the gateway's settings is wrong: it does not exist in the region, or it can only be called
    /// through an inference profile. AWS calls these a wrong request, but the client never sees the id.
    /// </summary>
    private static readonly string[] ModelMessages = ["The provided model identifier is invalid", "Invocation of model ID "];

    /// <summary>The whole request is refused because of the account, also called a wrong request.</summary>
    private static readonly string[] AccountMessages = ["Operation not allowed"];

    /// <summary>The failure of an HTTP error, with the body in OpenAI's shape, which holds for Anthropic's clients too.</summary>
    public static ProviderFailure Failure(HttpResponseMessage response, string? body, TimeSpan? retryAfter)
    {
        var status = (int)response.StatusCode;
        var error = Read(body);
        var exception = response.Headers.TryGetValues(ErrorTypeHeader, out var values) ? NameOf(values.FirstOrDefault()) : error.Exception;
        var cause = Cause(status, exception, error);
        var type = error.Type ?? ErrorType(cause, status);
        return new ProviderFailure(status, cause, cause == ProviderFailureCause.OutOfCredit ? "out_of_credit" : $"http_{status}",
            Body(type, error.Code ?? exception, error.Message), "application/json", retryAfter);
    }

    private static ProviderFailureCause Cause(int status, string? exception, in AwsError error)
    {
        if (exception is not null && CredentialExceptions.Contains(exception) || Begins(error.Message, CredentialMessages))
        {
            return ProviderFailureCause.CredentialRejected;
        }

        // The OpenAI-compatible path: 401 is a missing permission too, unless the message or the code says that the key is wrong.
        if (error.Code == "access_denied")
        {
            return ProviderFailureCause.AccessDenied;
        }

        if (status == 400 && Begins(error.Message, ModelMessages))
        {
            return ProviderFailureCause.ModelNotFound;
        }

        if (status == 400 && Begins(error.Message, AccountMessages))
        {
            return ProviderFailureCause.AccessDenied;
        }

        return exception switch
        {
            "AccessDeniedException" => ProviderFailureCause.AccessDenied,
            "ResourceNotFoundException" => ProviderFailureCause.ModelNotFound,
            "ThrottlingException" or "ModelNotReadyException" or "ServiceQuotaExceededException" => ProviderFailureCause.RateLimited,
            "ModelTimeoutException" => ProviderFailureCause.Timeout,
            "ModelErrorException" or "ModelStreamErrorException" or "InternalServerException" or "ServiceUnavailableException" => ProviderFailureCause.ServerError,
            // Not one of Bedrock's exceptions, or an endpoint that names none: the status, and the codes other providers use.
            _ => status == 424 ? ProviderFailureCause.ServerError : ProviderFailureCauses.Of(status, Body(error.Type, error.Code, error.Message)),
        };
    }

    /// <summary>
    /// Anthropic's name for the exception that ended a stream (<c>throttlingException</c>), which <see cref="StreamErrors"/> knows and a
    /// client of either API understands.
    /// </summary>
    public static string StreamErrorType(string exception) => exception.ToUpperInvariant() switch
    {
        "THROTTLINGEXCEPTION" => "rate_limit_error",
        "VALIDATIONEXCEPTION" => "invalid_request_error",
        "SERVICEUNAVAILABLEEXCEPTION" => "overloaded_error",
        "MODELTIMEOUTEXCEPTION" => "timeout_error",
        "ACCESSDENIEDEXCEPTION" => "permission_error",
        _ => "api_error",
    };

    /// <summary>The message of an AWS error body; null when there is none.</summary>
    public static string? Message(ReadOnlySpan<byte> payload) => Read(System.Text.Encoding.UTF8.GetString(payload)).Message;

    private static string ErrorType(ProviderFailureCause cause, int status) => cause switch
    {
        ProviderFailureCause.CredentialRejected => "authentication_error",
        ProviderFailureCause.AccessDenied => "permission_error",
        ProviderFailureCause.ModelNotFound => "not_found_error",
        ProviderFailureCause.RateLimited => "rate_limit_error",
        ProviderFailureCause.Timeout => "timeout_error",
        _ => status >= 500 || status == 424 ? "api_error" : "invalid_request_error",
    };

    private static string Body(string? type, string? code, string? message) =>
        new JsonObject { ["error"] = new JsonObject { ["type"] = type, ["code"] = code, ["message"] = message ?? DefaultMessage } }.ToJsonString();

    private static AwsError Read(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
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

            var error = root.TryGetProperty("error", out var nested) && nested.ValueKind == JsonValueKind.Object ? nested : root;
            return new AwsError(NameOf(Text(root, "__type")), Text(error, "type"), Text(error, "code"), Text(error, "message") ?? Text(error, "Message"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // not JSON, or a string that is not valid UTF-16
        {
            return default;
        }
    }

    /// <summary><c>com.amazon.coral.service#UnrecognizedClientException:http://…</c> → <c>UnrecognizedClientException</c>.</summary>
    private static string? NameOf(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return null;
        }

        var name = type[(type.IndexOf('#', StringComparison.Ordinal) + 1)..];
        var end = name.IndexOf(':', StringComparison.Ordinal);
        return end < 0 ? name : name[..end];
    }

    private static bool Begins(string? message, string[] starts) => message is not null && starts.Any(start => message.StartsWith(start, StringComparison.OrdinalIgnoreCase));

    private static string? Text(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private readonly record struct AwsError(string? Exception, string? Type, string? Code, string? Message);
}

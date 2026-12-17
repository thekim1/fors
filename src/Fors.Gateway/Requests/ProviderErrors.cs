using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;

namespace Fors.Gateway.Requests;

/// <summary>
/// What a client sees when a provider refuses its request (a 4xx that another provider would refuse too): the provider's
/// message, type, code and param in the client API's error shape (and structured <c>details</c> on Anthropic endpoints).
/// Internal provider metadata (inner errors, deployment names, organisation ids, regions) stays out. The body is not logged:
/// providers may quote the request.
/// </summary>
public static class ProviderErrors
{
    public const string DefaultMessage = "The provider rejected the request.";
    private const int MaxFieldLength = 1000;
    private const int MaxDetailsDepth = 6;
    private const int MaxDetailsJsonLength = 4096;

    private static readonly HashSet<string> InternalFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "innererror", "deployment", "region", "organization", "organisation", "resource",
    };

    public static string ClientBody(GatewayEndpoint endpoint, string? providerBody, string requestId)
    {
        var isAnthropic = GatewayEndpoints.Info(endpoint).IsAnthropic;
        string? message = null, type = null, code = null, param = null;
        JsonNode? details = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(providerBody) && JsonNode.Parse(providerBody) is JsonObject root)
            {
                // OpenAI and Anthropic nest the error; some on-premises servers put the fields at the top.
                var error = root["error"] as JsonObject ?? root;
                message = Text(error["message"]);
                type = Text(error["type"]);
                code = Text(error["code"]);
                param = Text(error["param"]);
                if (isAnthropic && error["details"] is { } rawDetails)
                {
                    details = SanitizeDetails(rawDetails, 0);
                    if (details is not null && details.ToJsonString().Length > MaxDetailsJsonLength)
                    {
                        details = null;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (an HTML error page from a proxy, say): only the default message is passed on.
        }

        if (isAnthropic)
        {
            var anthropicError = new JsonObject
            {
                ["type"] = type ?? "invalid_request_error",
                ["message"] = message ?? DefaultMessage,
            };
            if (details is not null)
            {
                anthropicError["details"] = details;
            }

            return new JsonObject
            {
                ["type"] = "error",
                ["error"] = anthropicError,
                ["request_id"] = requestId,
            }.ToJsonString();
        }

        return new JsonObject
        {
            ["error"] = new JsonObject
            {
                ["message"] = message ?? DefaultMessage,
                ["type"] = type ?? "invalid_request_error",
                ["code"] = code ?? GatewayErrorCodes.ProviderRejected,
                ["param"] = param,
                ["request_id"] = requestId,
            },
        }.ToJsonString();
    }

    private static JsonNode? SanitizeDetails(JsonNode? node, int depth)
    {
        if (node is null || depth > MaxDetailsDepth)
        {
            return null;
        }

        switch (node)
        {
            case JsonObject obj:
                var cleanObj = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    if (InternalFields.Contains(key))
                    {
                        continue;
                    }

                    var sanitized = SanitizeDetails(value, depth + 1);
                    if (sanitized is not null || value is null)
                    {
                        cleanObj[key] = sanitized;
                    }
                }

                return cleanObj;

            case JsonArray arr:
                var cleanArr = new JsonArray();
                foreach (var item in arr)
                {
                    var sanitized = SanitizeDetails(item, depth + 1);
                    if (sanitized is not null || item is null)
                    {
                        cleanArr.Add(sanitized);
                    }
                }

                return cleanArr;

            case JsonValue val:
                return val.GetValueKind() switch
                {
                    JsonValueKind.String => JsonValue.Create(SanitizeString(val.GetValue<string>())),
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => val.DeepClone(),
                    _ => null,
                };

            default:
                return null;
        }
    }

    private static string SanitizeString(string text)
    {
        var sb = new StringBuilder(Math.Min(text.Length, MaxFieldLength));
        foreach (var c in text)
        {
            if (sb.Length == MaxFieldLength)
            {
                break;
            }

            sb.Append(char.IsControl(c) ? ' ' : c);
        }

        return sb.ToString();
    }

    /// <summary>A string or number field, without control characters and at most <see cref="MaxFieldLength"/> characters.</summary>
    private static string? Text(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        var text = value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.Number => value.ToJsonString(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var sb = new StringBuilder(Math.Min(text.Length, MaxFieldLength));
        foreach (var c in text)
        {
            if (sb.Length == MaxFieldLength)
            {
                break;
            }

            sb.Append(char.IsControl(c) ? ' ' : c);
        }

        return sb.ToString();
    }
}

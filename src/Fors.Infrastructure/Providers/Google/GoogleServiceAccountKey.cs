using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Google;

/// <summary>
/// The JSON key of a Google Cloud service account, as it is stored for a Vertex AI provider. Not a record, whose <c>ToString</c>
/// would print the private key.
/// </summary>
public sealed class GoogleServiceAccountKey
{
    private readonly string _privateKey;

    private GoogleServiceAccountKey(string clientEmail, string? keyId, string? projectId, string privateKey) =>
        (ClientEmail, KeyId, ProjectId, _privateKey) = (clientEmail, keyId, projectId, privateKey);

    /// <summary>The service account.</summary>
    public string ClientEmail { get; }

    public string? KeyId { get; }

    /// <summary>The project the service account belongs to, which need not be the one that is called.</summary>
    public string? ProjectId { get; }

    /// <summary>
    /// False for anything but a service account's key with a usable private key. Google hands out other JSON files that look alike (a user's
    /// own login, a workload identity configuration), which cannot be used here.
    /// </summary>
    public static bool TryParse(string? credential, [NotNullWhen(true)] out GoogleServiceAccountKey? key)
    {
        key = null;
        if (string.IsNullOrWhiteSpace(credential))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(credential);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "type") != "service_account" || Text(root, "client_email") is not { } email || Text(root, "private_key") is not { } privateKey)
            {
                return false;
            }

            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKey);
            key = new GoogleServiceAccountKey(email, Text(root, "private_key_id"), Text(root, "project_id"), privateKey);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or CryptographicException or InvalidOperationException)
        {
            return false; // the exception may quote the key: it goes no further
        }
    }

    /// <summary>The key with only the fields that are used, as it is stored. Google's file has addresses beside them that say nothing about the account.</summary>
    public string ToCredential() => new JsonObject
    {
        ["type"] = "service_account",
        ["project_id"] = ProjectId,
        ["private_key_id"] = KeyId,
        ["private_key"] = _privateKey,
        ["client_email"] = ClientEmail,
    }.ToJsonString();

    /// <summary>
    /// The assertion that is exchanged for an access token: a JWT signed with the private key, valid for <paramref name="lifetime"/> (an hour at most).
    /// </summary>
    internal string CreateAssertion(string scope, string audience, DateTimeOffset now, TimeSpan lifetime)
    {
        var header = new JsonObject { ["alg"] = "RS256", ["typ"] = "JWT" };
        if (KeyId is not null)
        {
            header["kid"] = KeyId;
        }

        var issued = now.ToUnixTimeSeconds();
        var claims = new JsonObject
        {
            ["iss"] = ClientEmail,
            ["scope"] = scope,
            ["aud"] = audience,
            ["iat"] = issued,
            ["exp"] = issued + (long)lifetime.TotalSeconds,
        };
        var unsigned = $"{Encode(header)}.{Encode(claims)}";
        using var rsa = RSA.Create();
        rsa.ImportFromPem(_privateKey);
        return $"{unsigned}.{System.Buffers.Text.Base64Url.EncodeToString(rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))}";

        static string Encode(JsonObject part) => System.Buffers.Text.Base64Url.EncodeToString(Encoding.UTF8.GetBytes(part.ToJsonString()));
    }

    private static string? Text(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}

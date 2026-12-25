using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Fors.TestKit;

/// <summary>A Google service account's JSON key with a private key of its own, in the shape Google Cloud hands one out. It opens nothing.</summary>
public static class TestGoogleKey
{
    public const string ClientEmail = "fors@my-project.iam.gserviceaccount.com";

    public static string Create() => Create(out _);

    /// <summary><paramref name="publicKey"/> checks what the key has signed.</summary>
    public static string Create(out RSAParameters publicKey)
    {
        using var rsa = RSA.Create(2048);
        publicKey = rsa.ExportParameters(includePrivateParameters: false);
        return new JsonObject
        {
            ["type"] = "service_account",
            ["project_id"] = "my-project",
            ["private_key_id"] = "0123456789abcdef",
            ["private_key"] = rsa.ExportPkcs8PrivateKeyPem() + "\n",
            ["client_email"] = ClientEmail,
            ["client_id"] = "100000000000000000000",
            ["auth_uri"] = "https://accounts.google.com/o/oauth2/auth",
            ["token_uri"] = "https://oauth2.googleapis.com/token",
            ["universe_domain"] = "googleapis.com",
        }.ToJsonString();
    }
}

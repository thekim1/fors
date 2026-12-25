using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// Signs a request to AWS with Signature Version 4: the request, its body and the time are hashed and signed with a key derived
/// from the secret, which itself is never sent. AWS accepts the signature for a few minutes, so the clock must be right.
/// </summary>
public static class AwsSignature
{
    /// <summary>The service name Bedrock's runtime endpoint and control plane are signed for.</summary>
    public const string BedrockService = "bedrock";

    /// <summary>The service name of Bedrock's other endpoint, which counts the tokens of newer Claude models.</summary>
    public const string MantleService = "bedrock-mantle";

    private const string Algorithm = "AWS4-HMAC-SHA256";
    private const string DateHeader = "x-amz-date";
    private const string TokenHeader = "x-amz-security-token";

    /// <summary>What a path or query may contain unencoded (RFC 3986); a path also keeps its slashes.</summary>
    private static readonly SearchValues<char> Unreserved = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~");

    /// <summary>Adds the date, the session token if there is one, and the signature. <paramref name="body"/> is the request body as it is sent.</summary>
    public static void Sign(HttpRequestMessage request, ReadOnlySpan<byte> body, AwsAccessKey key, string region, DateTimeOffset now, string service = BedrockService)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(key);
        var uri = request.RequestUri ?? throw new ArgumentException("The request has no address.", nameof(request));
        var timestamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var date = timestamp[..8];
        request.Headers.TryAddWithoutValidation(DateHeader, timestamp);
        if (key.SessionToken is { } token)
        {
            request.Headers.TryAddWithoutValidation(TokenHeader, token);
        }

        // The signed headers in alphabetical order. The rest (User-Agent, traceparent) may be sent without being signed.
        var headers = new StringBuilder(256);
        var names = new StringBuilder(64);
        if (request.Content?.Headers.ContentType is { } contentType)
        {
            Add("content-type", contentType.ToString());
        }

        Add("host", uri.Authority);
        Add(DateHeader, timestamp);
        if (key.SessionToken is { } sessionToken)
        {
            Add(TokenHeader, sessionToken);
        }

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(body, hash);
        var canonical = $"{request.Method.Method}\n{CanonicalPath(uri.AbsolutePath)}\n{CanonicalQuery(uri.Query)}\n{headers}\n{names}\n{Convert.ToHexStringLower(hash)}";
        SHA256.HashData(Encoding.UTF8.GetBytes(canonical), hash);

        var scope = $"{date}/{region}/{service}/aws4_request";
        var toSign = $"{Algorithm}\n{timestamp}\n{scope}\n{Convert.ToHexStringLower(hash)}";
        var signingKey = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + key.Secret), date), region), service), "aws4_request");
        var signature = Convert.ToHexStringLower(Hmac(signingKey, toSign));
        request.Headers.TryAddWithoutValidation("Authorization", $"{Algorithm} Credential={key.Id}/{scope}, SignedHeaders={names}, Signature={signature}");

        void Add(string name, string value)
        {
            headers.Append(name).Append(':').Append(value.Trim()).Append('\n');
            names.Append(names.Length == 0 ? string.Empty : ";").Append(name);
        }
    }

    /// <summary>
    /// The path as it is sent, encoded once more, as every service but S3 wants it: a model id's colon is <c>%3A</c> in the
    /// address and <c>%253A</c> here.
    /// </summary>
    internal static string CanonicalPath(string path) => path.Length == 0 ? "/" : Encode(path, keepSlashes: true);

    /// <summary>The query's parameters sorted by name, each name and value encoded in one way whatever the address had.</summary>
    internal static string CanonicalQuery(string query)
    {
        if (query.Length <= 1)
        {
            return string.Empty;
        }

        return string.Join('&', query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(parameter => parameter.Split('=', 2))
            .Select(parts => (Name: Encode(Uri.UnescapeDataString(parts[0]), false), Value: parts.Length == 1 ? string.Empty : Encode(Uri.UnescapeDataString(parts[1]), false)))
            .OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={p.Value}"));
    }

    private static string Encode(string text, bool keepSlashes)
    {
        if (!text.AsSpan().ContainsAnyExcept(Unreserved))
        {
            return text;
        }

        var encoded = new StringBuilder(text.Length + 16);
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if ((c == '/' && keepSlashes) || (char.IsAscii(c) && Unreserved.Contains(c)))
            {
                encoded.Append(c);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return encoded.ToString();
    }

    private static byte[] Hmac(byte[] key, string text) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text));
}

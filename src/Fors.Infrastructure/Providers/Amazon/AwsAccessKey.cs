using System.Diagnostics.CodeAnalysis;

namespace Fors.Infrastructure.Providers.Amazon;

/// <summary>
/// An AWS access key as it is stored for an Amazon Bedrock provider: <c>ACCESS_KEY_ID:SECRET_ACCESS_KEY</c>, with
/// <c>:SESSION_TOKEN</c> after it for temporary credentials. None of the three can contain a colon. Not a record, whose
/// <c>ToString</c> would print the secret.
/// </summary>
public sealed class AwsAccessKey
{
    internal AwsAccessKey(string id, string secret, string? sessionToken) => (Id, Secret, SessionToken) = (id, secret, sessionToken);

    public string Id { get; }

    public string Secret { get; }

    public string? SessionToken { get; }

    /// <summary>False for anything that cannot be an access key, such as a Bedrock API key given with the wrong authentication.</summary>
    public static bool TryParse(string? credential, [NotNullWhen(true)] out AwsAccessKey? key)
    {
        key = null;
        var parts = credential?.Trim().Split(':') ?? [];
        if (parts.Length is not (2 or 3) || parts[0].Length is < 16 or > 128 || !parts[0].All(char.IsAsciiLetterOrDigit) ||
            parts[1].Length < 16 || parts.Any(part => part.Length == 0 || part.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))))
        {
            return false;
        }

        key = new AwsAccessKey(parts[0], parts[1], parts.Length == 3 ? parts[2] : null);
        return true;
    }
}

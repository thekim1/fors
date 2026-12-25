using System.Collections.Frozen;
using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers.Anthropic;

/// <summary>
/// Where Claude models are called. Anthropic, Amazon Bedrock and Vertex AI serve the same Messages API: what differs is the
/// address, a few fields of the body, where pictures may come from, and how a stream is sent.
/// </summary>
/// <param name="Version">The body's <c>anthropic_version</c>; null for Anthropic itself, which takes it in a header.</param>
/// <param name="LeftOut">Fields of the body that the platform refuses, since the address says the same.</param>
/// <param name="FetchesUrls">Whether a picture can be an address that the platform fetches; otherwise it has to be in the request.</param>
/// <param name="Streams">How a stream is sent.</param>
public sealed record ClaudePlatform(string? Version, IReadOnlySet<string> LeftOut, bool FetchesUrls, StreamFormat Streams)
{
    private const string VersionField = "anthropic_version";

    public static ClaudePlatform Anthropic { get; } = new(null, FrozenSet<string>.Empty, FetchesUrls: true, StreamFormat.ServerSentEvents);

    /// <summary>InvokeModel on Bedrock's runtime endpoint. This version is the one that every Claude model takes there.</summary>
    public static ClaudePlatform AmazonBedrock { get; } =
        new("bedrock-2023-05-31", FrozenSet.Create(StringComparer.Ordinal, "model", "stream"), FetchesUrls: false, StreamFormat.AwsModelEvents);

    /// <summary>Vertex AI's <c>rawPredict</c>. This version is the one that every Claude model takes there.</summary>
    public static ClaudePlatform VertexAI { get; } =
        new("vertex-2023-10-16", FrozenSet.Create(StringComparer.Ordinal, "model"), FetchesUrls: false, StreamFormat.ServerSentEvents);

    /// <summary>A Messages request as this platform takes it, with the fields of <paramref name="add"/> and without those of <paramref name="leaveOut"/>.</summary>
    internal PooledJsonContent Content(JsonObject body, JsonObject? add = null, IReadOnlySet<string>? leaveOut = null)
    {
        if (Version is null && add is null && leaveOut is null)
        {
            return new PooledJsonContent(body);
        }

        add ??= [];
        if (Version is not null)
        {
            add[VersionField] = Version;
        }

        return new PooledJsonContent(body, leaveOut is null ? LeftOut : LeftOut.Union(leaveOut).ToHashSet(StringComparer.Ordinal), add);
    }
}

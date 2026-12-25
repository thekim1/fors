using System.Text.RegularExpressions;
using Fors.Domain.Entities;

namespace Fors.Domain.Providers;

/// <summary>
/// Vertex AI addresses and model ids. A provider is one Google Cloud project in one location,
/// <c>https://&lt;host&gt;/v1/projects/&lt;project&gt;/locations/&lt;location&gt;</c>, and the gateway adds what each model needs:
/// the OpenAI-compatible endpoint for Gemini and open models, Anthropic's format for Claude, Google's own for embeddings.
/// </summary>
public static partial class VertexEndpoint
{
    /// <summary>Google Cloud locations inside the EU/EEA; <c>eu</c> is the multi-region. London and Zurich are not.</summary>
    private static readonly HashSet<string> EuLocations = new(StringComparer.OrdinalIgnoreCase)
    {
        "eu", "europe-central2", "europe-north1", "europe-north2", "europe-southwest1", "europe-west1", "europe-west3", "europe-west4",
        "europe-west8", "europe-west9", "europe-west10", "europe-west12",
    };

    /// <summary>
    /// The base URL requests are sent to: the location's address without what follows it, since the console and the
    /// documentation show the address with the endpoint (<c>…/endpoints/openapi</c>). Other addresses as entered.
    /// </summary>
    public static string RequestBaseUrl(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return Location().Match(baseUrl) is { Success: true } match ? baseUrl[..(match.Index + match.Length)] : baseUrl.TrimEnd('/');
    }

    /// <summary>The project the address names, or null.</summary>
    public static string? ProjectName(string baseUrl) => Location().Match(baseUrl) is { Success: true } match ? match.Groups["project"].Value : null;

    /// <summary>The location the address names (<c>europe-west1</c>, <c>eu</c>, <c>global</c>), or null.</summary>
    public static string? LocationName(string baseUrl) => Location().Match(baseUrl) is { Success: true } match ? match.Groups["location"].Value.ToLowerInvariant() : null;

    /// <summary>
    /// Whether requests may be processed outside the EU/EEA: any location but those inside it. <c>global</c> is one of them,
    /// since Google then chooses the region.
    /// </summary>
    public static bool MayLeaveEu(string baseUrl) => LocationName(baseUrl) is { } location && !EuLocations.Contains(location);

    /// <summary>Whether <paramref name="deployment"/> is Claude, which Vertex AI serves in Anthropic's format only.</summary>
    public static bool IsClaude(ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return ModelId(deployment.ModelName).StartsWith("claude", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The model in the OpenAI-compatible endpoint's form: it names the publisher (<c>google/gemini-…</c>,
    /// <c>openai/gpt-oss-120b-maas</c>), and one without a publisher is Google's.
    /// </summary>
    public static string PublisherModel(string upstreamModel)
    {
        ArgumentNullException.ThrowIfNull(upstreamModel);
        return upstreamModel.Contains('/', StringComparison.Ordinal) ? upstreamModel : $"google/{upstreamModel}";
    }

    /// <summary>The model without its publisher, as Claude's and Google's own endpoints take it.</summary>
    public static string ModelId(string upstreamModel)
    {
        ArgumentNullException.ThrowIfNull(upstreamModel);
        return upstreamModel[(upstreamModel.LastIndexOf('/') + 1)..];
    }

    /// <summary>What <paramref name="deployment"/> can be called for.</summary>
    public static ProviderCapabilities Capabilities(ModelDeployment deployment) =>
        IsClaude(deployment) ? ProviderTypes.AnthropicApi
        : deployment.Kind == ModelKind.Embedding ? ProviderCapabilities.Embeddings
        : ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming;

    [GeneratedRegex(@"/projects/(?<project>[^/?#]+)/locations/(?<location>[^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Location();
}

using System.Globalization;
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
    private const string GoogleHost = "aiplatform.googleapis.com";

    /// <summary>The location in which Google chooses the region.</summary>
    private const string Global = "global";

    /// <summary>Google Cloud locations inside the EU/EEA; <c>eu</c> is the multi-region. London and Zurich are not.</summary>
    private static readonly HashSet<string> EuLocations = new(StringComparer.OrdinalIgnoreCase)
    {
        "eu", "europe-central2", "europe-north1", "europe-north2", "europe-southwest1", "europe-west1", "europe-west3", "europe-west4",
        "europe-west8", "europe-west9", "europe-west10", "europe-west12",
    };

    /// <summary>
    /// What a request costs at a location other than <c>global</c>, compared with the global endpoint, for the models that
    /// Google charges more for there (<see cref="PriceFactor"/>).
    /// </summary>
    private const decimal LocationPriceFactor = 1.1m;

    /// <summary>
    /// The address of a project in a location: <c>global</c> has a host without a location, the multi-regions <c>eu</c> and
    /// <c>us</c> one of their own kind, and a region has its name in front.
    /// </summary>
    public static string BaseUrl(string project, string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        var host = location == Global ? GoogleHost
            : location.Contains('-', StringComparison.Ordinal) ? $"{location}-{GoogleHost}"
            : $"aiplatform.{location}.rep.googleapis.com";
        return $"https://{host}/v1/projects/{project}/locations/{location}";
    }

    /// <summary>
    /// What is wrong with the address of a Vertex AI provider, worded for the admin; null when nothing is. It names the
    /// location twice, in the host and in the path, and Google does not serve one location at another's host. Other hosts
    /// (a private endpoint, a proxy) only have to name the project and the location.
    /// </summary>
    public static string? AddressProblem(string baseUrl)
    {
        if (ProjectName(baseUrl) is not { } project || LocationName(baseUrl) is not { } location)
        {
            return $"Enter the address of a project and its location, for example {BaseUrl("<project>", "eu")}.";
        }

        var expected = BaseUrl(project, location);
        return Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".googleapis.com", StringComparison.OrdinalIgnoreCase) &&
               (!string.Equals(uri.Host, new Uri(expected).Host, StringComparison.OrdinalIgnoreCase) || !Version().IsMatch(uri.AbsolutePath))
            ? $"The address does not match the location {location}. Use {expected}."
            : null;
    }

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

    /// <summary>
    /// Where Google lists a publisher's models: beside the projects at the same host, so the question stays in the
    /// provider's location, and only in the preview version of the API.
    /// </summary>
    public static string PublisherModelsUrl(string baseUrl, string publisher)
    {
        var address = RequestBaseUrl(baseUrl);
        var projects = address.IndexOf("/projects/", StringComparison.OrdinalIgnoreCase);
        var root = projects < 0 ? address : address[..projects];
        root = VersionSegment().Replace(root, string.Empty);
        return $"{root}/v1beta1/publishers/{publisher}/models?pageSize=100";
    }

    /// <summary>
    /// What <paramref name="upstreamModel"/> costs at the address compared with Google's global endpoint, whose prices the
    /// price lists give: a tenth more in a region or multi-region, for Claude 4.5 and later and for generally available
    /// Gemini 3 models and later; the same for everything else.
    /// </summary>
    public static decimal PriceFactor(string baseUrl, string upstreamModel)
    {
        if (LocationName(baseUrl) is null or Global)
        {
            return 1;
        }

        var version = VersionInName().Match(ModelId(upstreamModel));
        var number = version.Success ? decimal.Parse($"{version.Groups["major"].Value}.{(version.Groups["minor"].Success ? version.Groups["minor"].Value : "0")}", CultureInfo.InvariantCulture) : 0;
        var costsMore = version.Groups["family"].Value.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
            ? number >= 4.5m
            : number >= 3 && !upstreamModel.Contains("preview", StringComparison.OrdinalIgnoreCase);
        return costsMore ? LocationPriceFactor : 1;
    }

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

    /// <summary>
    /// <c>claude-opus-4-6</c>, <c>claude-haiku-4-5@20251001</c>, <c>claude-sonnet-4@20250514</c>, <c>gemini-3.5-flash</c>,
    /// <c>gemini-4-neon</c>: the version has one or two digits, a date eight.
    /// </summary>
    [GeneratedRegex(@"^(?<family>claude-[a-z]+|gemini)-(?<major>\d{1,2})([-.](?<minor>\d{1,2}))?(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionInName();

    [GeneratedRegex(@"/v\d[a-z0-9]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionSegment();

    [GeneratedRegex(@"^/v\d[a-z0-9]*/projects/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    [GeneratedRegex(@"/projects/(?<project>[^/?#]+)/locations/(?<location>[^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Location();
}

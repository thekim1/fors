using System.Globalization;
using System.Text.RegularExpressions;
using Fors.Domain.Entities;

namespace Fors.Domain.Providers;

/// <summary>The API of Amazon Bedrock's runtime endpoint that serves a model (<see cref="BedrockEndpoint.Api"/>).</summary>
public enum BedrockApi
{
    /// <summary>None the gateway speaks: image, video, speech and reranking models, and embeddings in another format.</summary>
    None = 0,

    /// <summary>InvokeModel in Anthropic's Messages format: Claude.</summary>
    Claude = 1,

    /// <summary>The OpenAI-compatible API at <c>/openai/v1</c>: OpenAI's and xAI's models, and others that have the Responses API there.</summary>
    OpenAI = 2,

    /// <summary>Converse, Bedrock's own chat API that covers every chat model.</summary>
    Converse = 3,

    /// <summary>InvokeModel in the publisher's embedding format: Amazon Titan text embeddings and Cohere Embed.</summary>
    Embeddings = 4,
}

/// <summary>
/// Amazon Bedrock addresses and model ids. A provider is one AWS region's runtime endpoint
/// (<c>https://bedrock-runtime.&lt;region&gt;.amazonaws.com</c>, in the AWS European Sovereign Cloud <c>….amazonaws.eu</c>),
/// which has several APIs; the model id decides which of them serves a model. An id starts with its publisher (<c>anthropic.claude-…</c>); a cross-region inference profile puts a
/// geography in front of it (<c>eu.anthropic.claude-…</c>, <c>global.…</c>), which decides where AWS processes the request.
/// </summary>
public static partial class BedrockEndpoint
{
    /// <summary>Paths of the runtime endpoint's APIs, which an admin may have copied along with the address.</summary>
    private static readonly string[] ApiPaths = ["/openai/v1", "/openai", "/anthropic/v1", "/anthropic", "/model"];

    /// <summary>
    /// What <c>/openai/v1</c> on the runtime endpoint serves with both Chat Completions and the Responses API. A model that is
    /// missing here is called through Converse, which has every chat model but no Responses API.
    /// </summary>
    private static readonly string[] OpenAIModels = ["openai.", "xai.", "moonshotai.kimi-k3", "zai.glm-5.3", "zai.glm-5.4", "amazon.ergo-"];

    /// <summary>OpenAI's open-weight models have no Responses API on the runtime endpoint.</summary>
    private const string OpenWeightModels = "openai.gpt-oss";

    /// <summary>
    /// The regions of the AWS European Sovereign Cloud (<c>eusc-de-east-1</c>) start with this. It is a separate cloud inside
    /// the EU, with accounts and host names of its own.
    /// </summary>
    private const string SovereignRegions = "eusc-";

    /// <summary>AWS's other regions inside the EU/EEA. London (eu-west-2) and Zurich (eu-central-2) are not.</summary>
    private static readonly HashSet<string> EuRegions = new(StringComparer.OrdinalIgnoreCase)
    {
        "eu-central-1", "eu-north-1", "eu-south-1", "eu-south-2", "eu-west-1", "eu-west-3",
    };

    /// <summary>The base URL requests are sent to: the address without the path of one of its APIs.</summary>
    public static string RequestBaseUrl(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        var address = baseUrl.TrimEnd('/');
        var path = ApiPaths.FirstOrDefault(p => address.EndsWith(p, StringComparison.OrdinalIgnoreCase));
        return path is null ? address : address[..^path.Length].TrimEnd('/');
    }

    /// <summary>
    /// The AWS region in a Bedrock address, which signing needs: the public endpoint, its FIPS and dual-stack variants and an
    /// interface VPC endpoint (<c>….bedrock-runtime.&lt;region&gt;.vpce.amazonaws.com</c>). Null for any other host.
    /// </summary>
    public static string? Region(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && RegionInHost().Match(uri.Host) is { Success: true } match
            ? match.Groups["region"].Value.ToLowerInvariant()
            : null;

    /// <summary>
    /// Whether the address is Bedrock's other endpoint, <c>bedrock-mantle</c>. It is an ordinary OpenAI-compatible server with
    /// an API key (docs/providers-and-models.md) and has none of the APIs this provider type calls.
    /// </summary>
    public static bool IsMantle(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.Host.Contains("bedrock-mantle", StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>bedrock-mantle</c> endpoint of the address's region, which counts tokens for newer Claude models; null without a region.</summary>
    public static string? MantleBaseUrl(string baseUrl) =>
        Region(baseUrl) is { } region ? $"https://bedrock-mantle.{region}.{(IsSovereign(region) ? "api.amazonwebservices.eu" : "api.aws")}" : null;

    /// <summary>
    /// The control plane of the region, which lists the models (the runtime endpoint cannot):
    /// <c>https://bedrock.&lt;region&gt;.amazonaws.com</c>. For an address without a region (a proxy), the address itself.
    /// </summary>
    public static string ControlPlaneBaseUrl(string baseUrl)
    {
        var address = RequestBaseUrl(baseUrl);
        if (Region(address) is not { } region)
        {
            return address;
        }

        var uri = new Uri(address);
        const string runtime = "bedrock-runtime";
        return uri.Host.StartsWith(runtime, StringComparison.OrdinalIgnoreCase)
            ? $"{uri.Scheme}://bedrock{uri.Authority[runtime.Length..]}"
            : $"https://bedrock.{region}.{Domain(region)}"; // a VPC endpoint of the runtime does not serve the control plane
    }

    /// <summary>
    /// What is wrong with the address of a Bedrock provider, worded for the admin; null when nothing is. AWS has three
    /// endpoints with similar names, and only one of them has the APIs this provider type calls.
    /// </summary>
    /// <param name="signs">The provider signs requests with an access key, which AWS checks against the region.</param>
    public static string? AddressProblem(string baseUrl, bool signs)
    {
        var region = Region(baseUrl);
        var runtime = $"https://bedrock-runtime.{region ?? "<region>"}.{Domain(region)}";
        var isRuntime = Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.Host.Contains("bedrock-runtime", StringComparison.OrdinalIgnoreCase);
        return IsMantle(baseUrl)
                ? $"This is Bedrock's OpenAI-compatible endpoint. Add it with the type OpenAI-compatible and a Bedrock API key, or use {runtime} here."
            : region is not null && !isRuntime
                ? $"This address lists models but does not run them. Use {runtime}."
            : region is null && (signs || isRuntime)
                ? $"The address must name one AWS region: {runtime}, for example with eu-north-1."
            : null;
    }

    /// <summary>
    /// The model's id without geography, for choosing its API: the base model when an admin or discovery named one (an
    /// application inference profile or provisioned throughput has an ARN that says nothing about the model), else the id
    /// itself or the one an ARN ends with. Lower case.
    /// </summary>
    public static string ModelId(ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var id = IdOf(deployment.ModelName);
        return (Geography(id) is { } geography ? id[(geography.Length + 1)..] : id).ToLowerInvariant();
    }

    /// <summary>
    /// The geography a cross-region inference profile starts with (<c>eu</c>, <c>us</c>, <c>global</c>, <c>apac</c>,
    /// <c>us-gov</c> …); null for a model of the region itself. Publishers have longer names than the two letters of a country
    /// or continent, so a new geography is recognised too.
    /// </summary>
    public static string? Geography(string modelId)
    {
        ArgumentNullException.ThrowIfNull(modelId);
        var id = IdOf(modelId);
        var dot = id.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || !id.AsSpan(dot + 1).Contains('.'))
        {
            return null; // publisher.model has one dot at least; a profile has another in front of the publisher
        }

        var first = id[..dot];
        return (first.Length == 2 && first.All(char.IsAsciiLetter)) || first.ToLowerInvariant() is "global" or "apac" or "us-gov" ? first.ToLowerInvariant() : null;
    }

    /// <summary>The API that serves <paramref name="deployment"/>.</summary>
    public static BedrockApi Api(ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var id = ModelId(deployment);
        if (deployment.Kind == ModelKind.Embedding)
        {
            return id.StartsWith("amazon.titan-embed-", StringComparison.Ordinal) && !id.StartsWith("amazon.titan-embed-image", StringComparison.Ordinal)
                || id.StartsWith("cohere.embed-", StringComparison.Ordinal) ? BedrockApi.Embeddings : BedrockApi.None;
        }

        if (deployment.Kind != ModelKind.Chat)
        {
            return BedrockApi.None;
        }

        // "claude" alone: the base model an admin typed for an ARN.
        if (id.StartsWith("anthropic.", StringComparison.Ordinal) || id.StartsWith("claude", StringComparison.Ordinal))
        {
            return BedrockApi.Claude;
        }

        // The OpenAI-compatible API takes ids of models and system-defined profiles only, Converse every ARN.
        return !IsArn(deployment.UpstreamModel) && OpenAIModels.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal))
            ? BedrockApi.OpenAI
            : BedrockApi.Converse;
    }

    /// <summary>
    /// Whether the runtime endpoint counts the tokens of a request to this Claude model: it does up to version 4.6. AWS counts for newer ones at
    /// <see cref="MantleBaseUrl"/>.
    /// </summary>
    public static bool CountsTokens(ModelDeployment deployment)
    {
        var version = ClaudeVersion().Match(ModelId(deployment));
        return version.Groups["major"] is { Success: true } major && int.Parse(major.ValueSpan, CultureInfo.InvariantCulture) is var number &&
            (number < 4 || (number == 4 && (version.Groups["minor"] is not { Success: true } minor || int.Parse(minor.ValueSpan, CultureInfo.InvariantCulture) <= 6)));
    }

    /// <summary>What <paramref name="deployment"/> can be called for; nothing when no API the gateway speaks serves it.</summary>
    public static ProviderCapabilities Capabilities(ModelDeployment deployment) => Api(deployment) switch
    {
        BedrockApi.Claude => ProviderTypes.AnthropicApi,
        BedrockApi.OpenAI => ModelId(deployment).StartsWith(OpenWeightModels, StringComparison.Ordinal)
            ? ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming
            : ProviderCapabilities.ChatCompletions | ProviderCapabilities.Responses | ProviderCapabilities.Streaming,
        BedrockApi.Converse => ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming,
        BedrockApi.Embeddings => ProviderCapabilities.Embeddings,
        _ => ProviderCapabilities.None,
    };

    /// <summary>
    /// Whether requests may be processed outside the EU/EEA, as far as the address and the model id say: the region is outside
    /// it, or the inference profile's geography is another than <c>eu</c> (<c>global</c> is every commercial region). An
    /// application inference profile's ARN does not tell, and neither does a proxy's address. Pass <paramref name="modelId"/>
    /// null to ask about the address alone.
    /// </summary>
    public static bool MayLeaveEu(string baseUrl, string? modelId)
    {
        if (Region(baseUrl) is { } region && !IsEuRegion(region))
        {
            return true;
        }

        return modelId is not null && Geography(modelId) is { } geography && geography != "eu";
    }

    /// <summary>Whether <paramref name="region"/> is an AWS region inside the EU/EEA.</summary>
    public static bool IsEuRegion(string region) => IsSovereign(region) || EuRegions.Contains(region);

    private static bool IsSovereign(string? region) => region?.StartsWith(SovereignRegions, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>What the host names of a region's endpoints end with.</summary>
    private static string Domain(string? region) => IsSovereign(region) ? "amazonaws.eu" : "amazonaws.com";

    public static bool IsArn(string modelId)
    {
        ArgumentNullException.ThrowIfNull(modelId);
        return modelId.StartsWith("arn:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The id at the end of an ARN (<c>…:inference-profile/eu.anthropic.claude-…</c>), else the text itself.</summary>
    private static string IdOf(string modelId)
    {
        var id = modelId.Trim();
        return IsArn(id) ? id[(id.LastIndexOf('/') + 1)..] : id;
    }

    /// <summary><c>claude-opus-4-6-v1</c>, <c>claude-sonnet-4-20250514-v1:0</c>, <c>claude-3-5-haiku-20241022-v1:0</c>: a version has one or two digits, a date eight.</summary>
    [GeneratedRegex(@"claude-([a-z]+-)?(?<major>\d{1,2})(-(?<minor>\d{1,2}))?(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex ClaudeVersion();

    [GeneratedRegex(@"(^|\.)bedrock(-runtime|-mantle)?(-fips)?\.(?<region>[a-z]{2,4}(-[a-z]+)+-\d+)\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegionInHost();
}

using Fors.Domain.Entities;

namespace Fors.Domain.Providers;

/// <summary>Gemini API addresses and model names, and what Google's models need whether they are called there or on Vertex AI.</summary>
public static class GeminiEndpoint
{
    private const string Host = "generativelanguage.googleapis.com";

    /// <summary>The OpenAI-compatible endpoint of the Gemini API.</summary>
    public const string DefaultBaseUrl = $"https://{Host}/v1beta/openai";

    /// <summary>
    /// The base URL requests are sent to. Google's documentation shows the address with and without the API version and the
    /// OpenAI path; on Google's host all of them become <see cref="DefaultBaseUrl"/>. Other addresses as entered.
    /// </summary>
    public static string RequestBaseUrl(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.TrimEnd('/') is "" or "/v1beta" or "/v1"
            ? DefaultBaseUrl
            : baseUrl.TrimEnd('/');
    }

    /// <summary>
    /// Where Google lists the models (<c>…/v1beta/models</c>, as many to a page as it allows), with what each of them can be
    /// called for, which the OpenAI-compatible list lacks.
    /// </summary>
    public static string ModelsUrl(string baseUrl)
    {
        var address = RequestBaseUrl(baseUrl);
        const string compatible = "/openai";
        return $"{(address.EndsWith(compatible, StringComparison.OrdinalIgnoreCase) ? address[..^compatible.Length] : address)}/models?pageSize=1000";
    }

    /// <summary>
    /// Whether the model wants the thought signature of its earlier tool calls back: Gemini 3 and later refuse a tool call
    /// in the current turn without one.
    /// </summary>
    public static bool NeedsThoughtSignatures(ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var model = VertexEndpoint.ModelId(deployment.ModelName);
        return model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)
            && !model.StartsWith("gemini-1", StringComparison.OrdinalIgnoreCase) && !model.StartsWith("gemini-2", StringComparison.OrdinalIgnoreCase);
    }
}

using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers.Google;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// The Gemini API. Its OpenAI-compatible list has ids only, so the models come from Google's own one, which says what each of
/// them can be called for. That list takes the key in Google's header.
/// </summary>
internal sealed partial class GeminiModels(ProviderAccount provider) : ProviderModels(provider)
{
    /// <summary>Google's image models: gemini-…-image and the ones named after Nano Banana.</summary>
    [GeneratedRegex("-image|banana", RegexOptions.IgnoreCase)]
    internal static partial Regex ImageModel();

    public override Uri ListUri => Address(() => new Uri(GeminiEndpoint.ModelsUrl(Provider.BaseUrl)));

    public override ValueTask AuthenticateAsync(HttpRequestMessage request, string? credential, GoogleAccessTokens googleTokens, CancellationToken ct)
    {
        request.Headers.TryAddWithoutValidation(GeminiEndpoint.ApiKeyHeader, credential);
        return ValueTask.CompletedTask;
    }

    /// <summary>Google answers 400 to a key it does not know.</summary>
    public override string Hint(HttpStatusCode status) =>
        status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "Check the API key." : "Check the address.";

    public override async Task<(JsonNode? Body, bool Complete)> ReadAsync(ProviderConnection connection, CancellationToken ct)
    {
        var (models, complete) = await PagesAsync(connection, ListUri, "models", "nextPageToken", "pageToken", ct);
        return (models is null ? null : ListOf(models.Select(Entry)), complete);
    }

    public override Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DiscoveredModel>>([.. items.OfType<JsonObject>().Select(Map).OfType<DiscoveredModel>()]);

    /// <summary>The model under the id requests use, which has no <c>models/</c> in front.</summary>
    private static JsonObject Entry(JsonObject model)
    {
        var name = ModelEntry.Text(model, "name");
        var id = name?[(name.LastIndexOf('/') + 1)..];
        return new JsonObject
        {
            ["id"] = id,
            ["display_name"] = ModelEntry.Text(model, "displayName") ?? id,
            ["context_length"] = model["inputTokenLimit"]?.DeepClone(),
            ["methods"] = model["supportedGenerationMethods"]?.DeepClone(),
        };
    }

    /// <summary>Models for text, pictures and embeddings; not those for video, music and live audio, which have other methods.</summary>
    private static DiscoveredModel? Map(JsonObject item)
    {
        var methods = (item["methods"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ModelEntry.Map(item) is not { } model ? null
            : methods.Contains("embedContent") ? model with { Kind = ModelKind.Embedding }
            : !methods.Contains("generateContent") ? null
            : model with { Kind = ImageModel().IsMatch(model.Id) ? ModelKind.Image : ModelKind.Chat };
    }
}

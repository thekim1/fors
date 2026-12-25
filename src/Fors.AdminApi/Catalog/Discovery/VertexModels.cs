using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Vertex AI. Google lists what each publisher has in Model Garden, not what a project may call: a model may still have to be
/// enabled there, or be missing from the location. So the list is for choosing models (Gemini, Claude and Google's
/// embeddings), and nothing is concluded from a model that is not in it. Open models have several forms in Model Garden, of
/// which only some can be called without a deployment, so an admin adds them by hand.
/// </summary>
internal sealed partial class VertexModels(ProviderAccount provider) : ProviderModels(provider)
{
    private const string Google = "google";
    private const string Anthropic = "anthropic";

    /// <summary>The names of the models the gateway calls: chat with Gemini and Claude, and text embeddings.</summary>
    [GeneratedRegex("^(claude-|gemini-|text-embedding-|text-multilingual-embedding-)", RegexOptions.IgnoreCase)]
    private static partial Regex Callable();

    /// <summary>Speech and live audio, which have other APIs.</summary>
    [GeneratedRegex("-(live|tts|audio)|^gemini-live", RegexOptions.IgnoreCase)]
    private static partial Regex Speech();

    /// <summary>Claude's snapshot date, which is part of the model's id: claude-haiku-4-5@20251001.</summary>
    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex SnapshotDate();

    public override Uri ListUri => Publisher(Google);

    private Uri Publisher(string publisher) => Address(() => new Uri(VertexEndpoint.PublisherModelsUrl(Provider.BaseUrl, publisher)));

    public override string Hint(HttpStatusCode status) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
        ? "Check that the service account has the role Agent Platform User (roles/aiplatform.user) and that the API aiplatform.googleapis.com is enabled in its project. Models can also be added by hand."
        : "Check the project and the location in the address. Models can also be added by hand.";

    protected override string NotAuthenticated(ProviderFailure failure) => failure.Cause switch
    {
        ProviderFailureCause.CredentialRejected => $"Google did not accept the service account's key ({failure.Reason}). Check that the account and the key are enabled in Google Cloud.",
        _ when failure.Reason == ProviderFailure.CredentialInvalid.Reason => base.NotAuthenticated(failure),
        _ => $"Google's sign-in service did not answer ({failure.Reason}). Check that this server can reach oauth2.googleapis.com.",
    };

    public override async Task<(JsonNode? Body, bool Complete)> ReadAsync(ProviderConnection connection, CancellationToken ct)
    {
        var google = ListAsync(Google);
        var anthropic = ListAsync(Anthropic);
        await Task.WhenAll(google, anthropic);
        var (models, complete) = await google;
        var (claude, claudeComplete) = await anthropic;
        return models is null || claude is null ? (null, false) : (ListOf(models.Concat(claude).Select(Entry)), complete && claudeComplete);

        Task<(IReadOnlyList<JsonObject>? Items, bool Complete)> ListAsync(string publisher) =>
            PagesAsync(connection, Publisher(publisher), "publisherModels", "nextPageToken", "pageToken", ct);
    }

    public override Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DiscoveredModel>>(
        [
            .. items.OfType<JsonObject>().Select(item => ModelEntry.Map(item)).OfType<DiscoveredModel>()
                .Where(m => Callable().IsMatch(m.Id) && !Speech().IsMatch(m.Id) && !GeminiModels.ImageModel().IsMatch(m.Id))
                .DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase),
        ]);

    private static JsonObject Entry(JsonObject model)
    {
        var id = ModelEntry.Text(model, "name") is { } name ? VertexEndpoint.ModelId(name) : null;
        return new JsonObject
        {
            ["id"] = id is not null && id.StartsWith("claude-", StringComparison.OrdinalIgnoreCase) && !id.Contains('@', StringComparison.Ordinal) &&
                     ModelEntry.Text(model, "versionId") is { } version && SnapshotDate().IsMatch(version)
                ? $"{id}@{version}"
                : id,
        };
    }
}

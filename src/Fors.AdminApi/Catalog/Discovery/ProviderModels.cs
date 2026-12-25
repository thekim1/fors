using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Google;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// How a provider lists its models: the address and headers, how many pages there are, and what an entry means. This class
/// is the OpenAI way (<c>GET …/models</c>), which most servers follow; a provider that differs has a class of its own that
/// overrides only its differences, chosen in <see cref="For"/>.
/// </summary>
internal class ProviderModels(ProviderAccount provider)
{
    /// <summary>How many pages of a list are followed; one with more is read as incomplete.</summary>
    protected const int MaxPages = 20;

    protected ProviderAccount Provider { get; } = provider;

    /// <summary>
    /// The class for a provider. Claude on Foundry is an Anthropic provider (…services.ai.azure.com/anthropic/v1), but only
    /// Foundry's project API lists what is deployed.
    /// </summary>
    public static ProviderModels For(ProviderAccount provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.Type switch
        {
            ProviderType.AzureAIFoundry => new FoundryModels(provider, claudeOnly: false),
            ProviderType.Anthropic when FoundryEndpoint.IsFoundryHost(provider.BaseUrl) => new FoundryModels(provider, claudeOnly: true),
            ProviderType.Anthropic => new AnthropicModels(provider),
            ProviderType.Ollama or ProviderType.OllamaCloud => new OllamaModels(provider),
            ProviderType.Gdm => new GdmModels(provider),
            ProviderType.AmazonBedrock => new BedrockModels(provider),
            ProviderType.Gemini => new GeminiModels(provider),
            ProviderType.VertexAI => new VertexModels(provider),
            var type when !ModelDiscovery.CanList(type) =>
                throw new ApiFaultException(400, "Azure OpenAI cannot list deployments through its API. Add the models manually."),
            _ => new ProviderModels(provider),
        };
    }

    public virtual Uri ListUri => Address(() => ProviderTransport.BuildUri(Provider.BaseUrl, "models"));

    /// <summary>Authenticates a request that is otherwise ready to be sent; a fault says why it cannot be.</summary>
    public virtual async ValueTask AuthenticateAsync(HttpRequestMessage request, string? credential, GoogleAccessTokens googleTokens, CancellationToken ct)
    {
        if (await ProviderAuth.ApplyAsync(request, Provider, credential, googleTokens, TimeProvider.System, ct) is { } failure)
        {
            throw new ApiFaultException(502, NotAuthenticated(failure));
        }
    }

    /// <summary>Why the stored credential could not be used, before the provider was asked at all.</summary>
    protected virtual string NotAuthenticated(ProviderFailure failure) => "The stored credential cannot be used. Enter it again.";

    /// <summary>What the admin can check when the provider answers <paramref name="status"/>.</summary>
    public virtual string Hint(HttpStatusCode status) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
        ? "Check the API key."
        : "Check the address and the authentication method.";

    /// <summary>
    /// The list, and whether it is all of it. Anthropic pages its list; one page of 1000 holds every model today, but a list
    /// that says it has more is partial.
    /// </summary>
    public virtual async Task<(JsonNode? Body, bool Complete)> ReadAsync(ProviderConnection connection, CancellationToken ct)
    {
        var body = await connection.GetAsync(ListUri, ct);
        var more = body is JsonObject first && first["has_more"] is JsonValue flag && flag.TryGetValue<bool>(out var hasMore) && hasMore;
        return (body, !more);
    }

    /// <summary>The models of the list's entries, with what only this provider knows about them.</summary>
    public virtual Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DiscoveredModel>>([.. items.OfType<JsonObject>().Select(item => ModelEntry.Map(item)).OfType<DiscoveredModel>()]);

    /// <summary>Whether the model is one of the provider's saved models.</summary>
    public virtual bool IsAdded(DiscoveredModel model) =>
        Provider.Deployments.Any(d => string.Equals(d.UpstreamModel, model.UpstreamModel ?? model.Id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the provider can serve <paramref name="upstreamModel"/> without listing it, so that its absence says nothing.</summary>
    public virtual bool MayBeUnlisted(string upstreamModel) => false;

    /// <summary>
    /// The objects in <paramref name="name"/> of every page of a list whose pages name the next one with a token
    /// (<paramref name="tokenField"/>, sent back as <paramref name="tokenParameter"/>), and whether the last page was
    /// reached. Null when the answer is not such a list.
    /// </summary>
    protected static async Task<(IReadOnlyList<JsonObject>? Items, bool Complete)> PagesAsync(
        ProviderConnection connection, Uri uri, string name, string tokenField, string tokenParameter, CancellationToken ct)
    {
        List<JsonObject>? all = null;
        var next = uri;
        for (var page = 0; page < MaxPages; page++)
        {
            if (await connection.GetAsync(next, ct) is not JsonObject body)
            {
                return (all, false);
            }

            // Google leaves out a list that is empty, but then it says nothing else either.
            var items = body[name] as JsonArray;
            if (items is null && body.Count > 0 && body[tokenField] is null)
            {
                return (all, false);
            }

            (all ??= []).AddRange((items ?? []).OfType<JsonObject>());
            if (ModelEntry.Text(body, tokenField) is not { Length: > 0 } token)
            {
                return (all, true);
            }

            next = new Uri(QueryHelpers.AddQueryString(uri.AbsoluteUri, tokenParameter, token));
        }
        return (all, false);
    }

    /// <summary>A list in the form the rest of discovery reads.</summary>
    protected static JsonObject ListOf(IEnumerable<JsonObject> entries) => new() { ["data"] = new JsonArray([.. entries]) };

    /// <summary>The address <paramref name="build"/> makes from the base URL; one the admin mistyped is a fault, not an error.</summary>
    protected static Uri Address(Func<Uri> build)
    {
        try
        {
            return build();
        }
        catch (UriFormatException)
        {
            throw new ApiFaultException(400, "The provider's address is invalid.");
        }
    }
}

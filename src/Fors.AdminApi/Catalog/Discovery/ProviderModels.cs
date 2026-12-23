using System.Net;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// How a provider lists its models: the address and headers, how many pages there are, and what an entry means. This class
/// is the OpenAI way (<c>GET …/models</c>), which most servers follow; a provider that differs has a class of its own that
/// overrides only its differences, chosen in <see cref="For"/>.
/// </summary>
internal class ProviderModels(ProviderAccount provider)
{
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
            var type when !ModelDiscovery.CanList(type) =>
                throw new ApiFaultException(400, "Azure OpenAI cannot list deployments through its API. Add the models manually."),
            _ => new ProviderModels(provider),
        };
    }

    public virtual Uri ListUri => Address(() => ProviderTransport.BuildUri(Provider.BaseUrl, "models"));

    public virtual void Authenticate(HttpRequestMessage request, string? credential) => ProviderAuth.Apply(request, Provider, credential);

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
        Provider.Deployments.Any(d => string.Equals(d.UpstreamModel, model.Id, StringComparison.OrdinalIgnoreCase));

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

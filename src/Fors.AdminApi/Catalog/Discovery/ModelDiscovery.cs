using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Lists the models an upstream provider exposes, using the provider's stored credential. Doubles as a
/// connection test. Providers rarely publish prices or capabilities, so those fields are best effort.
/// What is the same for every provider is here; how each provider lists its models is in its <see cref="ProviderModels"/>.
/// </summary>
public static class ModelDiscovery
{
    public const string HttpClientName = "provider-discovery";

    /// <summary>
    /// The provider's models. With <paramref name="requireHttps"/> (production) only an https base URL is called, the same
    /// rule the gateway applies to provider calls. When the provider is in the models.dev list (Amazon Bedrock, Anthropic,
    /// Gemini, Ollama Cloud, OpenAI, OpenRouter, Vertex AI), a model gets what the provider does not report from it: price, capability tags, context window
    /// and a description; an Azure deployment is looked up by the model behind it (<c>BaseModel</c>).
    /// </summary>
    public static async Task<DiscoveryOutcome> DiscoverAsync(
        ProviderAccount provider, HttpClient http, CredentialProtector protector, bool requireHttps, CancellationToken ct, DiscoverySources? sources = null)
    {
        sources ??= DiscoverySources.None;
        var models = ProviderModels.For(provider);
        var connection = Connect(provider, models, http, protector, requireHttps);
        var listing = await ReadAsync(models, connection, ct);

        var found = await models.MapAsync(listing.Items, connection, sources, ct);
        var list = sources.ModelList is not null && ModelList.ProviderId(provider) is not null ? await sources.ModelList(ct) : ModelList.Empty;
        return new DiscoveryOutcome(
            [.. found
                .Select(m => list.Find(provider, m.BaseModel ?? m.Id, m.Kind) is { } listed ? Enrich(m, listed) : m)
                .Where(m => !ModelEntry.IsUnsupported(m))
                .Select(m => m with { AlreadyAdded = models.IsAdded(m) })
                .OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)],
            listing, (models as GdmModels)?.Catalog);
    }

    /// <summary>Whether the provider's model list can be read at all (Azure OpenAI cannot list its deployments).</summary>
    public static bool CanList(ProviderType type) => type != ProviderType.AzureOpenAI;

    /// <summary>
    /// Whether a model that is missing from the list is no longer offered. Vertex AI lists Google's catalogue and not what the
    /// project may call, so its list is good for finding models but says nothing about the ones that are saved.
    /// </summary>
    public static bool TellsAvailability(ProviderType type) => CanList(type) && type != ProviderType.VertexAI;

    /// <summary>
    /// Reads the provider's model list only, without prices or details: what the availability check needs
    /// (docs/model-availability.md). Throws <see cref="ApiFaultException"/> with the reason when the list cannot be read.
    /// </summary>
    public static async Task<ModelListing> ListAsync(ProviderAccount provider, HttpClient http, CredentialProtector protector, bool requireHttps, CancellationToken ct)
    {
        var models = ProviderModels.For(provider);
        return await ReadAsync(models, Connect(provider, models, http, protector, requireHttps), ct);
    }

    private static ProviderConnection Connect(ProviderAccount provider, ProviderModels models, HttpClient http, CredentialProtector protector, bool requireHttps)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(protector);
        if (!ProviderTransport.IsPermitted(models.ListUri, requireHttps))
        {
            throw new ApiFaultException(400, "The provider's address must use https.");
        }
        return new ProviderConnection(http, models, protector.Unprotect(provider.EncryptedCredential));
    }

    /// <summary>One read of the list (all Foundry pages), within <see cref="ProviderConnection.Timeout"/>.</summary>
    private static async Task<ModelListing> ReadAsync(ProviderModels models, ProviderConnection connection, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProviderConnection.Timeout);
        try
        {
            var (body, complete) = await models.ReadAsync(connection, timeout.Token);
            var items = body switch
            {
                JsonArray array => array,
                JsonObject obj => (obj["data"] ?? obj["models"] ?? obj["value"]) as JsonArray,
                _ => null,
            };
            return new ModelListing(items ?? throw new ApiFaultException(502, "The provider returned no model list."), complete) { MayBeUnlisted = models.MayBeUnlisted };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiFaultException(504, "The provider did not answer in time.");
        }
        catch (HttpRequestException e) when (ProviderAddressException.In(e) is { } refused)
        {
            throw new ApiFaultException(400, refused.Message);
        }
        catch (HttpRequestException)
        {
            throw new ApiFaultException(502, "Could not connect to the provider. Check the address.");
        }
        catch (JsonException)
        {
            throw new ApiFaultException(502, "The provider returned an unexpected answer and does not seem to have a model list.");
        }
    }

    /// <summary>What the provider did not report, from the models.dev list.</summary>
    private static DiscoveredModel Enrich(DiscoveredModel m, ListModel listed) => m with
    {
        Price = m.Price ?? listed.Price?.ToRates(),
        PriceSource = m.Price is null && listed.Price is not null ? $"models.dev list price: {listed.Key}" : m.PriceSource,
        Features = m.Features.Length > 0 ? m.Features : listed.Features,
        ContextWindow = m.ContextWindow ?? listed.ContextWindow,
        Description = m.Description ?? listed.Description,
    };
}

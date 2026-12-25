using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog.Discovery;

/// <param name="PriceSource">Where a suggested price came from, e.g. the Azure list price meters of a Foundry deployment.</param>
/// <param name="Description">From models.dev when the provider has a list.</param>
/// <param name="BaseModel">The model behind an Azure deployment.</param>
/// <param name="Publisher">The publisher of a Foundry deployment's model (Cohere).</param>
/// <param name="Residency">Where the deployment processes data, suggested from its deployment type (Foundry) or inference profile (Bedrock); null = the provider's.</param>
/// <param name="UpstreamModel">What the provider expects when it differs from Id (GDM bills quality=advanced as docling-advanced, but the request still goes to docling with the quality field). Null means Id.</param>
/// <param name="RetiresOn">The day the provider retires the model, when it publishes one (docs/model-availability.md, Retirement dates).</param>
public sealed record DiscoveredModel(
    string Id,
    string DisplayName,
    ModelKind Kind,
    ParameterProfile ParameterProfile,
    int? ContextWindow,
    string[] Features,
    PriceRates? Price,
    bool AlreadyAdded,
    string? PriceSource = null,
    string? Description = null,
    string? BaseModel = null,
    string? Publisher = null,
    DataResidency? Residency = null,
    string? UpstreamModel = null,
    DateOnly? RetiresOn = null);

/// <summary>What discovery found, the listing it read and, for a GDM provider, the public catalogue.</summary>
public sealed record DiscoveryOutcome(DiscoveredModel[] Models, ModelListing Listing, GdmCatalog? Gdm);

/// <summary>
/// Where discovery finds what a provider's own list lacks. Each is read only for a provider that needs it; one that is left
/// out is not used.
/// </summary>
/// <param name="AzurePrices">The Azure list prices, for Foundry deployments.</param>
/// <param name="ModelList">The models.dev list: price, capabilities, context window and description.</param>
/// <param name="GdmCatalog">GDM's public catalogue: type, context window and list price in SEK.</param>
/// <param name="GdmRate">The rate GDM's prices are converted at; without one they are left out.</param>
public sealed record DiscoverySources(
    Func<CancellationToken, Task<IReadOnlyList<AzurePriceMeter>>>? AzurePrices = null,
    Func<CancellationToken, Task<ModelList>>? ModelList = null,
    Func<CancellationToken, Task<GdmCatalog>>? GdmCatalog = null,
    GdmExchangeRate? GdmRate = null)
{
    public static readonly DiscoverySources None = new();
}

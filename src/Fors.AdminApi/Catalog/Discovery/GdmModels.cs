using System.Text.Json.Nodes;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Gdm;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// GDM. Its authenticated list has ids only; its public catalogue supplies the type, context window and list price. A public
/// price is used only when an administrator chose the SEK/USD rate (the fixed <c>Admin:GdmSekPerUsd</c>, or Riksbanken's
/// for a provider with <c>riksbankExchangeRate</c>), and only in a unit Fors models.
/// </summary>
internal sealed class GdmModels(ProviderAccount provider) : ProviderModels(provider)
{
    private const string Document = "docling";

    /// <summary>The public catalogue the models were read with; null before that, or when none was given.</summary>
    public GdmCatalog? Catalog { get; private set; }

    public override async Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct)
    {
        Catalog = await CatalogAsync(sources, ct);
        var models = items.OfType<JsonObject>().Select(item => ModelEntry.Map(item)).OfType<DiscoveredModel>().Select(m => Describe(m, sources.GdmRate)).ToList();

        // GDM documents quality=advanced as a separate billing model, docling-advanced, but it is not in /models and
        // the request is still a docling request with quality=advanced. Offer it so an admin can give it its own
        // per-page price and route advanced requests to it. Its public price is used if GDM publishes one; otherwise
        // the price is entered by hand, since no price is guessed.
        if (models.Any(m => Is(m.Id, Document)) && !models.Any(m => Is(m.Id, GdmModelKinds.AdvancedDocument)))
        {
            var advanced = Describe(ModelEntry.Named(GdmModelKinds.AdvancedDocument), sources.GdmRate);
            models.Add(advanced with
            {
                Description = "Docling advanced (VLM/Granite Docling) for difficult pages; requests are sent to docling with quality=advanced.",
                PriceSource = advanced.PriceSource ??
                    "GDM bills quality=advanced as docling-advanced; enter its per-page price (the public catalogue does not list one)",
            });
        }
        return models;
    }

    /// <summary>
    /// docling and docling-advanced share the upstream model name; the billing name (BaseModel, or the discovered name by
    /// default) is what tells an added pair apart. Standard and advanced must not mark each other as already added.
    /// </summary>
    public override bool IsAdded(DiscoveredModel model) => Provider.Deployments.Any(d =>
        Is(d.UpstreamModel, model.UpstreamModel ?? model.Id) && (Is(d.BaseModel, model.BaseModel) || Is(d.Name, model.Id)));

    /// <summary>A failure must not stop discovery: the known-id map still classifies the models GDM ships today.</summary>
    private static async Task<GdmCatalog?> CatalogAsync(DiscoverySources sources, CancellationToken ct)
    {
        try
        {
            return sources.GdmCatalog is null ? null : await sources.GdmCatalog(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return GdmCatalog.Empty;
        }
    }

    /// <summary>The model with what the public catalogue says about it.</summary>
    private DiscoveredModel Describe(DiscoveredModel model, GdmExchangeRate? rate)
    {
        var listed = Catalog?.Find(model.Id);
        var price = listed is not null && rate is not null ? GdmPriceConverter.ToListPrice(listed.Price, rate.SekPerUsd)?.ToRates() : null;
        var priceSource = listed is null ? null
            : rate is null && Provider.RiksbankExchangeRate ? "GDM public list price is in SEK, and Riksbanken's rate is not available yet; enter the price or try again later"
            : rate is null ? "GDM public list price is in SEK; set Admin:GdmSekPerUsd or turn on Riksbanken's rate for the provider to use it"
            : price is null ? "GDM's public price has no unit Fors stores; enter the price in the model"
            : $"GDM public list: gdm/{model.Id}{rate.SourceSuffix}";
        string[] features = listed is null ? [] : [.. GdmPriceConverter.Features(listed.Types).Distinct().Order()];
        // The price follows the billing name, not the upstream docling model, so it never picks up docling's price.
        var advanced = Is(model.Id, GdmModelKinds.AdvancedDocument);
        return model with
        {
            Kind = listed?.Kind ?? GdmModelKinds.FromId(model.Id) ?? model.Kind,
            ContextWindow = listed?.ContextWindow ?? model.ContextWindow,
            Price = price,
            PriceSource = priceSource,
            Description = listed?.Description ?? model.Description,
            Features = features.Length > 0 ? features : model.Features,
            BaseModel = advanced ? GdmModelKinds.AdvancedDocument : null,
            UpstreamModel = advanced ? Document : null,
            RetiresOn = ModelListing.Day(listed?.RetiresAt),
        };
    }

    private static bool Is(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

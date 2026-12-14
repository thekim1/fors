using Fors.AdminApi.Catalog.Pricing;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>
/// Converts GDM's public SEK prices to the USD prices Fors stores. A rate is required: an exchange rate is an
/// accounting decision, so the caller must configure it rather than the gateway silently choosing one. Token, audio
/// duration, megapixel and page prices are converted; units GDM does not price stay empty.
/// </summary>
public static class GdmPriceConverter
{
    /// <summary>The price list of GDM providers converted at the fixed <c>Admin:GdmSekPerUsd</c>.</summary>
    public const string ListId = "gdm";

    /// <summary>The price list of GDM providers that convert at Riksbanken's daily rate.</summary>
    public const string RiksbankListId = "gdm-riksbank";

    /// <summary>
    /// How far a price converted at Riksbanken's rate may drift from the model's current price before a new price is
    /// added: the rate moves a little every banking day, and a new price per model per day says nothing.
    /// </summary>
    public const decimal RiksbankTolerance = 0.02m;

    public static IReadOnlyDictionary<string, ListModel> ToListModels(GdmCatalog catalog, GdmExchangeRate? rate)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var result = new Dictionary<string, ListModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in catalog.Models)
        {
            var key = $"gdm/{model.Id}";
            var price = rate is not null ? ToListPrice(model.Price, rate.SekPerUsd) : null;
            result[model.Id] = new ListModel(
                key,
                price,
                model.Description is { Length: > 1000 } description ? description[..1000] : model.Description,
                model.ContextWindow,
                Features(model.Types),
                Source: $"GDM public list: {key}{rate?.SourceSuffix}")
            {
                PriceTolerance = rate?.Date is not null ? RiksbankTolerance : 0,
            };
        }

        return result;
    }

    public static DiscoveredPrice? ToDiscoveredPrice(GdmCatalogPrice price, decimal sekPerUsd) =>
        ToListPrice(price, sekPerUsd) is { } list
            ? new DiscoveredPrice(list.Input, list.CacheRead ?? list.Input, list.Output, list.AudioInput ?? 0, list.AudioOutput ?? 0,
                CacheWriteInputPerMillionUsd: list.CacheWrite, AudioPerMinuteUsd: list.AudioPerMinute ?? 0, PerPageUsd: list.PerPage ?? 0,
                PerMegapixelUsd: list.PerMegapixel ?? 0)
            : null;

    public static ListPrice? ToListPrice(GdmCatalogPrice price, decimal sekPerUsd)
    {
        ArgumentNullException.ThrowIfNull(price);
        if (sekPerUsd <= 0)
        {
            return null;
        }

        var hasTokens = price.InputPerMillionSek is not null;
        var hasDuration = price.HourSek is not null;
        var hasPage = price.PageSek is not null;
        var hasMegapixel = price.MegapixelSek is not null;
        if (!hasTokens && !hasDuration && !hasPage && !hasMegapixel)
        {
            return null;
        }

        var input = SekToUsd(price.InputPerMillionSek ?? 0, sekPerUsd);
        var output = SekToUsd(price.OutputPerMillionSek ?? 0, sekPerUsd);
        var perMinute = hasDuration
            ? Math.Round(price.HourSek!.Value / sekPerUsd / 60m, 10, MidpointRounding.AwayFromZero)
            : (decimal?)null;
        var perPage = hasPage ? SekToUsd(price.PageSek!.Value, sekPerUsd) : (decimal?)null;
        var perMegapixel = hasMegapixel ? SekToUsd(price.MegapixelSek!.Value, sekPerUsd) : (decimal?)null;
        return input > 0 || output > 0 || perMinute > 0 || perPage > 0 || perMegapixel > 0
            ? new ListPrice(input, output, AudioPerMinute: perMinute, PerPage: perPage, PerMegapixel: perMegapixel)
            : null;
    }

    private static decimal SekToUsd(decimal sek, decimal sekPerUsd) =>
        Math.Round(sek / sekPerUsd, 6, MidpointRounding.AwayFromZero);

    public static string[] Features(string[] types) =>
    [
        .. (types.Contains("image", StringComparer.OrdinalIgnoreCase) ? ["image generation"] : Array.Empty<string>()),
        .. (types.Contains("speech", StringComparer.OrdinalIgnoreCase) ? ["audio"] : Array.Empty<string>()),
        .. (types.Contains("transcription", StringComparer.OrdinalIgnoreCase) ? ["audio"] : Array.Empty<string>()),
    ];
}
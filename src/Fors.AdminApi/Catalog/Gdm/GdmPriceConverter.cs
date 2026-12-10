using Fors.AdminApi.Catalog.Pricing;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>
/// Converts GDM's public SEK prices to the USD prices Fors stores. A rate is required: an exchange rate is an
/// accounting decision, so the caller must configure it rather than the gateway silently choosing one. Price units
/// Fors does not model yet (megapixel, page) are left for the model's admin to enter.
/// </summary>
public static class GdmPriceConverter
{
    public static IReadOnlyDictionary<string, ListModel> ToListModels(GdmCatalog catalog, decimal? sekPerUsd)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var result = new Dictionary<string, ListModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in catalog.Models)
        {
            var key = $"gdm/{model.Id}";
            var price = sekPerUsd is { } rate ? ToListPrice(model.Price, rate) : null;
            result[model.Id] = new ListModel(
                key,
                price,
                model.Description is { Length: > 1000 } description ? description[..1000] : model.Description,
                model.ContextWindow,
                Features(model.Types),
                Source: $"GDM public list: {key}");
        }

        return result;
    }

    public static DiscoveredPrice? ToDiscoveredPrice(GdmCatalogPrice price, decimal sekPerUsd) =>
        ToListPrice(price, sekPerUsd) is { } list
            ? new DiscoveredPrice(list.Input, list.CacheRead ?? list.Input, list.Output, list.AudioInput ?? 0, list.AudioOutput ?? 0,
                CacheWriteInputPerMillionUsd: list.CacheWrite, AudioPerMinuteUsd: list.AudioPerMinute ?? 0)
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
        if (!hasTokens && !hasDuration)
        {
            // Image megapixels and document pages need their own price units; they are not silently treated as tokens.
            return null;
        }

        var input = SekToUsd(price.InputPerMillionSek ?? 0, sekPerUsd);
        var output = SekToUsd(price.OutputPerMillionSek ?? 0, sekPerUsd);
        var perMinute = hasDuration
            ? Math.Round(price.HourSek!.Value / sekPerUsd / 60m, 10, MidpointRounding.AwayFromZero)
            : (decimal?)null;
        return input > 0 || output > 0 || perMinute > 0
            ? new ListPrice(input, output, AudioPerMinute: perMinute)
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
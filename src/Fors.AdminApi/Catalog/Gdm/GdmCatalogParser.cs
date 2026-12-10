using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>The public GDM page could not be read as a model catalogue.</summary>
public sealed class GdmCatalogException(string message) : Exception(message);

/// <summary>
/// Reads GDM's public Next.js React Server Components payload. The page is requested with <c>RSC: 1</c>; its model
/// catalogue is an object <c>{ "models": [...] }</c> in one of the payload's JSON rows. This is deliberately isolated:
/// GDM's supported pricing API can replace it without touching discovery or price synchronisation.
/// </summary>
public static class GdmCatalogParser
{
    public static GdmCatalog Parse(string rsc)
    {
        ArgumentNullException.ThrowIfNull(rsc);
        foreach (var raw in rsc.Split('\n'))
        {
            var line = raw.Trim();
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            JsonNode? row;
            try
            {
                row = JsonNode.Parse(line[(colon + 1)..]);
            }
            catch (JsonException)
            {
                continue; // Not every RSC row is plain JSON.
            }

            if (FindModels(row) is not { } models)
            {
                continue;
            }

            var parsed = models.OfType<JsonObject>().Select(Read).OfType<GdmCatalogModel>().ToArray();
            if (parsed.Length == 0)
            {
                break;
            }

            return new GdmCatalog(parsed);
        }

        throw new GdmCatalogException("The GDM page did not contain a model catalogue.");
    }

    /// <summary>Finds the first object with a non-empty <c>models</c> array whose entries look like GDM's catalogue.</summary>
    private static JsonArray? FindModels(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["models"] is JsonArray models && models.OfType<JsonObject>().Any(m => m["id"] is not null && m["price"] is JsonObject))
                {
                    return models;
                }

                foreach (var child in obj)
                {
                    if (FindModels(child.Value) is { } found)
                    {
                        return found;
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (FindModels(child) is { } found)
                    {
                        return found;
                    }
                }

                break;
        }

        return null;
    }

    private static GdmCatalogModel? Read(JsonObject model)
    {
        var id = Text(model, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var price = model["price"] as JsonObject;
        return new GdmCatalogModel(
            id,
            model["types"] is JsonArray types
                ? [.. types.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var type) ? type.ToLowerInvariant() : null).OfType<string>()]
                : [],
            Context(Text(model, "context")),
            Text(model, "description"),
            Text(model, "lifecycle"),
            Date(Text(model, "retiresAt")),
            new GdmCatalogPrice(
                Number(price, "input"),
                Number(price, "output"),
                Number(price, "hour"),
                Number(price, "megapixel"),
                Number(price, "page")));
    }

    private static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private static decimal? Number(JsonObject? obj, string name) =>
        obj?[name] is JsonValue value && value.TryGetValue<decimal>(out var number) && number >= 0 ? number : null;

    /// <summary>GDM writes context sizes with ordinary, non-breaking and narrow non-breaking spaces.</summary>
    private static int? Context(string? text) =>
        text is { Length: > 0 } && int.TryParse(new string([.. text.Where(char.IsDigit)]), NumberStyles.None, CultureInfo.InvariantCulture, out var tokens) && tokens > 0
            ? tokens
            : null;

    private static DateTimeOffset? Date(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;
}
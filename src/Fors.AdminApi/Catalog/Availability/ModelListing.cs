using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fors.Domain.Entities;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>
/// A provider's model list as discovery read it. Whether it counts, and when a model counts as listed, are defined in
/// docs/model-availability.md (<i>Which listings count</i>, <i>When a model counts as listed</i>).
/// </summary>
public sealed partial class ModelListing
{
    private readonly HashSet<string> _ids;

    public ModelListing(JsonArray items, bool complete)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = items;
        Complete = complete;
        _ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.OfType<JsonObject>())
        {
            foreach (var key in (ReadOnlySpan<string>)["id", "model", "name"])
            {
                if (item[key] is JsonValue v && v.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id))
                {
                    _ids.Add(WithoutLatestTag(id.Trim()));
                }
            }
        }
    }

    /// <summary>The list entries as the provider sent them (discovery maps and enriches them).</summary>
    public JsonArray Items { get; }

    /// <summary>False when the provider said there was more than was read (Anthropic <c>has_more</c>, Foundry pages beyond the limit).</summary>
    public bool Complete { get; }

    /// <summary>The ids, models and names the list holds, without an Ollama <c>:latest</c> tag.</summary>
    public IReadOnlyCollection<string> Ids => _ids;

    /// <summary>Complete and not empty: only such a listing may flag a model as unlisted.</summary>
    public bool IsConclusive => Complete && _ids.Count > 0;

    /// <summary>Why the listing does not count, for the provider's <c>ModelsCheckError</c>; null when it is conclusive.</summary>
    public string? InconclusiveReason =>
        !Complete ? "The provider's model list was incomplete (it has more pages than were read)."
        : _ids.Count == 0 ? "The provider returned an empty model list."
        : null;

    /// <summary>Whether the list holds the model, by its upstream model, an Ollama <c>:latest</c> tag aside, or a dated snapshot of it.</summary>
    public bool Lists(ModelDeployment model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var upstream = WithoutLatestTag(model.UpstreamModel.Trim());
        if (upstream.Length == 0)
        {
            return false;
        }
        if (_ids.Contains(upstream))
        {
            return true;
        }

        foreach (var id in _ids)
        {
            if (id.Length > upstream.Length + 1 && id.StartsWith(upstream, StringComparison.OrdinalIgnoreCase) && id[upstream.Length] == '-'
                && DateSuffix().IsMatch(id.AsSpan(upstream.Length + 1)))
            {
                return true;
            }
        }
        return false;
    }

    private static string WithoutLatestTag(string id) =>
        id.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) ? id[..^":latest".Length] : id;

    /// <summary>A snapshot date: <c>20250929</c> (Anthropic) or <c>2024-08-06</c> (OpenAI).</summary>
    [GeneratedRegex(@"^(\d{8}|\d{4}-\d{2}-\d{2})$")]
    private static partial Regex DateSuffix();
}

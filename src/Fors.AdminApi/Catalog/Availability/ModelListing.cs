using System.Globalization;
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
    /// <summary>The names in the list, each with the retirement date of its entry.</summary>
    private readonly Dictionary<string, DateOnly?> _entries = new(StringComparer.OrdinalIgnoreCase);

    public ModelListing(JsonArray items, bool complete)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items = items;
        Complete = complete;
        foreach (var item in items.OfType<JsonObject>())
        {
            var retiresOn = RetiresOn(item);
            foreach (var key in (ReadOnlySpan<string>)["id", "model", "name"])
            {
                if (item[key] is JsonValue v && v.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id))
                {
                    _entries.TryAdd(WithoutLatestTag(id.Trim()), retiresOn);
                }
            }
        }
    }

    /// <summary>The list entries as the provider sent them (discovery maps and enriches them).</summary>
    public JsonArray Items { get; }

    /// <summary>False when the provider said there was more than was read (Anthropic <c>has_more</c>, Foundry pages beyond the limit).</summary>
    public bool Complete { get; }

    /// <summary>The ids, models and names the list holds, without an Ollama <c>:latest</c> tag.</summary>
    public IReadOnlyCollection<string> Ids => _entries.Keys;

    /// <summary>Models the provider serves without listing them (an Amazon Bedrock ARN): they count as listed, without a date.</summary>
    public Func<string, bool>? MayBeUnlisted { get; init; }

    /// <summary>Complete and not empty: only such a listing may flag a model as unlisted.</summary>
    public bool IsConclusive => Complete && _entries.Count > 0;

    /// <summary>Why the listing does not count, for the provider's <c>ModelsCheckError</c>; null when it is conclusive.</summary>
    public string? InconclusiveReason =>
        !Complete ? "The provider's model list was incomplete (it has more pages than were read)."
        : _entries.Count == 0 ? "The provider returned an empty model list."
        : null;

    /// <summary>Whether the list holds the model, by its upstream model, an Ollama <c>:latest</c> tag aside, or a dated snapshot of it.</summary>
    public bool Lists(ModelDeployment model) => TryGetRetiresOn(model, out _);

    /// <summary>
    /// False when the list does not hold the model. Otherwise the retirement date of its entry, null when the entry has none:
    /// the entry of its own name, or for an alias the newest dated snapshot, which is what the provider serves for it.
    /// </summary>
    public bool TryGetRetiresOn(ModelDeployment model, out DateOnly? retiresOn)
    {
        ArgumentNullException.ThrowIfNull(model);
        retiresOn = null;
        var upstream = WithoutLatestTag(model.UpstreamModel.Trim());
        if (upstream.Length == 0)
        {
            return false;
        }
        if (_entries.TryGetValue(upstream, out retiresOn) || MayBeUnlisted?.Invoke(upstream) == true)
        {
            return true;
        }

        string? newest = null;
        foreach (var (id, date) in _entries)
        {
            if (id.Length > upstream.Length + 1 && id.StartsWith(upstream, StringComparison.OrdinalIgnoreCase) && id[upstream.Length] == '-'
                && DateSuffix().IsMatch(id.AsSpan(upstream.Length + 1)))
            {
                var snapshot = id[(upstream.Length + 1)..].Replace("-", "", StringComparison.Ordinal);
                if (newest is null || string.CompareOrdinal(snapshot, newest) > 0)
                {
                    (newest, retiresOn) = (snapshot, date);
                }
            }
        }
        return newest is not null;
    }

    /// <summary>
    /// The day the provider retires the model of a list entry, in UTC: Anthropic's <c>retires_at</c> (a time) or OpenAI's
    /// <c>shutdown_date</c> (a date). Null when it has neither, or one that is not a date.
    /// </summary>
    public static DateOnly? RetiresOn(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var key in (ReadOnlySpan<string>)["retires_at", "shutdown_date"])
        {
            if (item[key] is JsonValue v && v.TryGetValue<string>(out var text) &&
                DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                return Day(at);
            }
        }
        return null;
    }

    /// <summary>The UTC day of a time a provider published.</summary>
    public static DateOnly? Day(DateTimeOffset? at) => at is { } time ? DateOnly.FromDateTime(time.UtcDateTime) : null;

    private static string WithoutLatestTag(string id) =>
        id.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) ? id[..^":latest".Length] : id;

    /// <summary>A snapshot date: <c>20250929</c> (Anthropic) or <c>2024-08-06</c> (OpenAI).</summary>
    [GeneratedRegex(@"^(\d{8}|\d{4}-\d{2}-\d{2})$")]
    private static partial Regex DateSuffix();
}

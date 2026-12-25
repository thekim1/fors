using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fors.Domain.Pii;

/// <param name="Counts">How many of each built-in kind.</param>
/// <param name="Filters">How many each filter of the administrators' own found, by its name.</param>
/// <param name="OnlyRecorded">All of it was found by filters that only record, so no policy applies.</param>
/// <param name="Hints">Facts about what was found that help tell a false positive, never the values.</param>
public sealed record PiiScanResult(IReadOnlyDictionary<PiiCategory, int> Counts, IReadOnlyDictionary<string, int>? Filters = null, bool OnlyRecorded = false,
    PiiHints Hints = PiiHints.None)
{
    /// <summary>The length of the column it is stored in.</summary>
    public const int MaxSummaryLength = 200;

    public bool HasPii => Counts.Count > 0 || Filters is { Count: > 0 };

    /// <summary><c>Personnummer:2,Email:1,Diarienummer:1</c>: built-in kinds first, then as many filters as there is room for.</summary>
    public string? Summary
    {
        get
        {
            if (!HasPii)
            {
                return null;
            }

            var summary = string.Join(',', Counts.OrderBy(c => c.Key).Select(c => $"{c.Key}:{c.Value}"));
            foreach (var (name, count) in (Filters ?? new Dictionary<string, int>()).OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var next = summary.Length == 0 ? $"{name}:{count}" : $"{summary},{name}:{count}";
                if (next.Length > MaxSummaryLength)
                {
                    break;
                }

                summary = next;
            }

            return summary;
        }
    }
}

/// <summary>What the gateway must do with a request after PII scanning.</summary>
public enum PiiDecision
{
    Forward = 0,
    ForwardRedacted = 1,
    Block = 2,
    ForwardOnPremOnly = 3,
}

/// <summary>
/// Scans all user-provided string values inside an OpenAI/Anthropic JSON request body and optionally
/// redacts them in place. Structural fields (model, role, ids, base64 data, URLs) are skipped.
/// </summary>
public static class PiiJsonScanner
{
    private static readonly HashSet<string> SkippedProperties = new(StringComparer.Ordinal)
    {
        "model", "role", "type", "id", "tool_call_id", "call_id", "name", "url", "image_url", "data",
        // "user" is not here: it is free text the provider receives. "name" is skipped except on messages (see Walk).
        "encoding_format", "response_format", "tool_choice", "service_tier",
        "reasoning_effort", "previous_response_id", "media_type", "format", "detail", "file_id",
        // Base64 file payloads: matching them costs CPU per megabyte, and redacting a chance match would corrupt the file.
        "file_data", "file_url", "video_url",
        // Realtime events: base64 audio in input_audio parts, and event ids.
        "audio", "event_id", "previous_item_id", "item_id",
    };

    /// <summary>Raw base64 shorter than this is scanned: a short run of digits is valid base64 and may be an identity number.</summary>
    private const int MinRawBase64Length = 256;

    private static readonly SearchValues<char> Base64Chars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=-_");

    /// <summary>
    /// An <c>images</c>/<c>videos</c> array is skipped only when every element is media: a <c>data:</c> URL or a long run of
    /// base64. Text under those names (in metadata, tool arguments or any other endpoint) is still scanned.
    /// </summary>
    private static bool IsMedia(JsonArray items)
    {
        foreach (var item in items)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var text))
            {
                return false;
            }

            if (!IsMedia(text))
            {
                return false;
            }
        }

        return items.Count > 0;
    }

    private static bool IsMedia(string text) => text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || IsRawBase64(text);

    private static bool IsRawBase64(string text) => text.Length >= MinRawBase64Length && !text.AsSpan().ContainsAnyExcept(Base64Chars);

    /// <summary>A file in data a client made up; stricter than <see cref="IsMedia(string)"/>, since "data: 19900101-1234" is text there.</summary>
    private static bool IsFile(string text) => IsMedia(text)
        && (text.Length >= MinRawBase64Length || text.AsSpan().Contains(";base64,", StringComparison.OrdinalIgnoreCase))
        && !text.AsSpan().ContainsAny(' ', '\n');

    public static PiiScanResult Scan(JsonNode? body, bool redact, PiiFilterSet? filters = null)
    {
        var scan = new Finder(redact, filters ?? PiiFilterSet.Empty);
        Walk(body, name: null, free: false, scan);
        scan.Redact();
        return new PiiScanResult(scan.Counts, scan.Filters, scan.OnlyRecorded && scan.Filters is not null, scan.Hints);
    }

    /// <summary>
    /// The request's text (the same values the PII scan reads: messages, instructions, documents, never structural fields
    /// or base64 payloads), one value per line, keeping the last <paramref name="maxCharacters"/> characters: the most
    /// recent turns. For the content guard.
    /// </summary>
    public static string Text(JsonNode? body, int maxCharacters)
    {
        var collector = new TextCollector();
        Walk(body, name: null, free: false, collector);
        var text = string.Join('\n', collector.Parts);
        return text.Length <= maxCharacters ? text : text[^maxCharacters..];
    }

    public static PiiDecision Decide(PiiPolicy policy, PiiScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.HasPii || result.OnlyRecorded)
        {
            return PiiDecision.Forward;
        }

        return policy switch
        {
            PiiPolicy.Redact => PiiDecision.ForwardRedacted,
            PiiPolicy.Block => PiiDecision.Block,
            PiiPolicy.RerouteToOnPrem => PiiDecision.ForwardOnPremOnly,
            _ => PiiDecision.Forward,
        };
    }

    /// <summary>What is done with the text of a request, value by value.</summary>
    private interface IVisitor
    {
        /// <param name="name">The property the value (or the array it is in) belongs to.</param>
        /// <param name="free">It is in data a client made up (see <see cref="IsFreeData"/>).</param>
        void Text(JsonValue value, string text, string? name, bool free);

        /// <summary>A number or a property's name in data a client made up (see <see cref="IsFreeData"/>).</summary>
        void FreeNumber(JsonValue value, string? name);

        void FreeName(JsonObject parent, string name);
    }

    /// <summary>
    /// Data whose fields the client named: a tool call's input and metadata. There "id" or "name" may well hold a
    /// personnummer, and so may a number, so nothing but files is skipped.
    /// </summary>
    private static bool IsFreeData(JsonObject parent, string key, JsonNode? child) => child is JsonObject && key switch
    {
        "metadata" or "arguments" => true,
        "input" => (parent["type"] as JsonValue)?.TryGetValue<string>(out var type) == true && type.EndsWith("tool_use", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>Visits every value that is text to the provider; structural fields and file payloads are skipped.</summary>
    private static void Walk(JsonNode? node, string? name, bool free, IVisitor visitor)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj)
                {
                    if (free)
                    {
                        visitor.FreeName(obj, key);
                        Walk(child, key, free, visitor);
                        continue;
                    }

                    // A message's "name" (the participant) is free text; a tool's or function's name is not.
                    if (SkippedProperties.Contains(key) && child is not JsonObject and not JsonArray && !(key == "name" && obj.ContainsKey("role")))
                    {
                        continue;
                    }

                    if (key == "source" && child is JsonObject source)
                    {
                        WalkSource(source, visitor);
                        continue;
                    }

                    if (key is "image_url" or "data" && child is JsonObject)
                    {
                        continue; // image payloads
                    }

                    if (key is "images" or "videos" && child is JsonArray media && IsMedia(media))
                    {
                        continue; // SystemOne media payloads
                    }

                    // Google's models have one in every tool call, several thousand characters that say nothing to the guard and
                    // that a chance match would break.
                    if (key == "thought_signature" && child is JsonValue signature && signature.TryGetValue<string>(out var encoded) && IsRawBase64(encoded))
                    {
                        continue;
                    }

                    Walk(child, key, IsFreeData(obj, key, child), visitor);
                }

                break;

            case JsonArray arr:
                foreach (var item in arr)
                {
                    Walk(item, name, free, visitor);
                }

                break;

            case JsonValue value when value.TryGetValue<string>(out var text):
                if (!free || !IsFile(text))
                {
                    visitor.Text(value, text, name, free);
                }

                break;

            case JsonValue value when free && value.GetValueKind() == JsonValueKind.Number:
                visitor.FreeNumber(value, name);
                break;
        }
    }

    /// <summary>
    /// An Anthropic content-block <c>source</c>. Images and PDFs (<c>base64</c>, <c>url</c>, <c>file</c>) are files the guard
    /// cannot read; a plain-text document (<c>type: text</c>, the text in <c>data</c>) or a custom-content document
    /// (<c>type: content</c>) is text and is scanned like any message.
    /// </summary>
    private static void WalkSource(JsonObject source, IVisitor visitor)
    {
        switch ((source["type"] as JsonValue)?.TryGetValue<string>(out var type) == true ? type : null)
        {
            case "text":
                Walk(source["data"], "text", free: false, visitor);
                break;
            case "content":
                Walk(source["content"], "content", free: false, visitor);
                break;
        }
    }

    private sealed class TextCollector : IVisitor
    {
        public List<string> Parts { get; } = [];

        public void Text(JsonValue value, string text, string? name, bool free)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                Parts.Add(text);
            }
        }

        public void FreeNumber(JsonValue value, string? name)
        {
        }

        public void FreeName(JsonObject parent, string name)
        {
        }
    }

    /// <summary>Counts what the detector finds and, when redacting, notes the replacements: the tree cannot change while it is walked.</summary>
    private sealed class Finder(bool redact, PiiFilterSet filters) : IVisitor
    {
        private readonly List<(JsonValue Value, string Text)> _values = [];
        private readonly List<(JsonObject Parent, string Name, string Text)> _names = [];

        public Dictionary<PiiCategory, int> Counts { get; } = [];

        public Dictionary<string, int>? Filters { get; private set; }

        /// <summary>Something was found, and all of it only to be recorded.</summary>
        public bool OnlyRecorded { get; private set; } = true;

        public PiiHints Hints { get; private set; }

        public void Text(JsonValue value, string text, string? name, bool free)
        {
            if (Find(text, name, number: false, free) is { } redacted)
            {
                _values.Add((value, redacted));
            }
        }

        public void FreeNumber(JsonValue value, string? name)
        {
            // Only whole numbers of ten or twelve digits can be a personnummer; an amount or a time is no phone number.
            var digits = value.ToJsonString();
            if ((digits.Length is 10 or 12 || filters.HasFilters) && Find(digits, name, number: true, free: true) is { } redacted)
            {
                _values.Add((value, redacted));
            }
        }

        public void FreeName(JsonObject parent, string name)
        {
            if (Find(name, name: null, number: false, free: true) is { } redacted)
            {
                _names.Add((parent, name, redacted));
            }
        }

        public void Redact()
        {
            foreach (var (value, text) in _values)
            {
                value.ReplaceWith(JsonValue.Create(text));
            }

            foreach (var (parent, name, text) in _names)
            {
                var child = parent[name];
                parent.Remove(name);
                var unique = text;
                for (var i = 2; parent.ContainsKey(unique); i++)
                {
                    unique = $"{text} {i}";
                }

                parent[unique] = child;
            }
        }

        /// <summary>Counts what is found in <paramref name="original"/>; the redacted text when something was and it is to be replaced.</summary>
        private string? Find(string original, string? name, bool number, bool free)
        {
            // Look-alike digits and invisible characters are folded first; a redacted value is written in that form.
            var text = PiiDetector.Canonical(original);
            var matches = PiiDetector.Detect(text, PiiDetector.IsPersonnummerLabel(name), filters);
            if (number)
            {
                matches = [.. matches.Where(m => m.Filter is not null || m.Category is PiiCategory.Personnummer or PiiCategory.Samordningsnummer)];
            }

            var replace = false;
            foreach (var m in matches)
            {
                if (m.Category is { } category)
                {
                    Counts[category] = Counts.GetValueOrDefault(category) + 1;
                }
                else
                {
                    Filters ??= new Dictionary<string, int>(StringComparer.Ordinal);
                    Filters[m.Filter!.Name] = Filters.GetValueOrDefault(m.Filter.Name) + 1;
                }

                replace |= !m.RecordOnly;
                Hints |= m.Hints | (free ? PiiHints.InToolData : PiiHints.None);
            }

            OnlyRecorded &= !replace;
            return redact && replace ? PiiDetector.Redact(text, matches) : null;
        }
    }
}

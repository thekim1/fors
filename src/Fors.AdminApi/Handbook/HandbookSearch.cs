using System.Text.RegularExpressions;

namespace Fors.AdminApi.Handbook;

/// <summary>
/// Help's search: the handbook's sections ranked by the words they share with the query (BM25, where a word in a title, a
/// heading or a page's search words counts for more than one in the text). A word also matches its other endings, so
/// <c>nyckeln</c> finds <c>nyckel</c>, and words that stand together in a heading or a search phrase count for more. The words asked for are not kept or logged.
/// </summary>
public sealed partial class HandbookSearch
{
    public const int MaxQueryLength = 200;
    public const int MaxHits = 10;
    private const int MaxHitsPerPage = 3;
    private const int ExcerptLength = 180;

    /// <summary>The least part of the best section's score that a section needs to be shown.</summary>
    private const double WeakestShare = 0.25;
    private const double TitleWeight = 5, AlsoWeight = 5, HeadingWeight = 4, OtherEndingWeight = 0.7;

    /// <summary>The handbook's own pages come before a docs/ page that matches as well: they are written for the question.</summary>
    private const double HandbookPageWeight = 1.5;

    /// <summary>For a section with every word in its heading and title, or in one of its page's search phrases.</summary>
    private const double PhraseWeight = 2;

    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "a", "about", "after", "an", "and", "any", "are", "as", "at", "be", "been", "but", "by", "can", "did", "do", "does", "for", "from", "get", "gets",
        "got", "had", "has", "have", "how", "i", "if", "in", "into", "is", "it", "its", "just", "me", "my", "no", "not", "of", "on", "or", "our", "should",
        "so", "than", "that", "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "us", "was", "we", "were", "what", "when",
        "where", "which", "who", "whose", "why", "will", "with", "would", "you", "your",
        "alla", "allt", "att", "av", "bara", "blir", "blivit", "de", "dem", "den", "denna", "deras", "dess", "det", "detta", "dig", "din", "ditt", "du",
        "där", "efter", "eller", "en", "er", "ert", "ett", "från", "får", "för", "gå", "går", "gör", "göra", "ha", "hade", "han", "har", "hon", "hos", "hur",
        "här", "i", "in", "inte", "ja", "jag", "kan", "man", "med", "men", "mig", "min", "mina", "mitt", "mot", "nej", "ni", "nu", "när", "någon", "något",
        "några", "och", "om", "oss", "på", "sedan", "sig", "sin", "sina", "sitt", "ska", "skulle", "som", "så", "till", "ut", "utan", "vad", "var", "vara",
        "varför", "varit", "vi", "vid", "vilka", "vilken", "vilket", "vill", "vår", "våra", "vårt", "är", "även",
    };

    private readonly List<Entry> _entries = [];
    private readonly Dictionary<string, List<Posting>> _words = new(StringComparer.Ordinal);
    private readonly double _averageLength;

    public HandbookSearch(HandbookBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        foreach (var page in bundle.Pages)
        {
            foreach (var section in page.Page!.Sections)
            {
                Add(page.File, section);
            }
        }

        _averageLength = _entries.Count == 0 ? 1 : Math.Max(1, _entries.Average(e => e.Length));
    }

    public IReadOnlyList<HandbookSearchHit> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var all = Words(query).Distinct(StringComparer.Ordinal).ToList();
        var words = all.Where(w => !Ignored.Contains(w)).ToList();
        words = words.Count > 0 ? words : all;
        var scores = new Dictionary<int, (double Score, int Matched)>();
        foreach (var word in words)
        {
            foreach (var (entry, weight) in Matches(word))
            {
                var (score, matched) = scores.GetValueOrDefault(entry);
                scores[entry] = (score + weight, matched + 1);
            }
        }

        // A section with every word comes before one with a rare word only.
        var ranked = scores.Select(s => (Entry: _entries[s.Key], Score: s.Value.Score * Math.Pow((double)s.Value.Matched / words.Count, 2) * (IsPhrase(_entries[s.Key], words) || IsPhrase(_entries[s.Key], all) ? PhraseWeight : 1)))
            .OrderByDescending(s => s.Score).ThenBy(s => s.Entry.Order).ToList();
        var perPage = new Dictionary<string, int>(StringComparer.Ordinal);
        return
        [
            .. ranked.TakeWhile(s => s.Score >= ranked[0].Score * WeakestShare)
                .Where(s => (perPage[s.Entry.File.Path] = perPage.GetValueOrDefault(s.Entry.File.Path) + 1) <= MaxHitsPerPage)
                .Take(MaxHits)
                .Select(s => new HandbookSearchHit(s.Entry.File.Path, s.Entry.File.Title!, s.Entry.Section.Heading, s.Entry.Section.Anchor, Excerpt(s.Entry.Section.Text, words))),
        ];
    }

    private void Add(HandbookFile file, HandbookSection section)
    {
        if (file.Title is null)
        {
            return;
        }

        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        var text = WordsAndParts(section.Text).ToList();
        Count(text, 1);
        if (section.Anchor is null)
        {
            Count(Words(file.Title), TitleWeight);
            Count(file.Also.SelectMany(Words).Distinct(StringComparer.Ordinal), AlsoWeight);
        }
        else
        {
            Count(WordsAndParts(section.Heading), HeadingWeight);
            Count(Words(file.Title), 1);
        }

        IEnumerable<string> phrases = section.Anchor is null ? [file.Title, .. file.Also] : [$"{file.Title} {section.Heading}"];
        var order = _entries.Count;
        _entries.Add(new Entry(order, file, section, text.Count, [.. phrases.Select(p => WordsAndParts(p).ToArray())]));
        foreach (var (word, weight) in weights)
        {
            (_words.TryGetValue(word, out var postings) ? postings : _words[word] = []).Add(new Posting(order, weight));
        }

        void Count(IEnumerable<string> words, double weight)
        {
            foreach (var word in words)
            {
                weights[word] = weights.GetValueOrDefault(word) + weight;
            }
        }
    }

    private Dictionary<int, double> Matches(string word)
    {
        var found = new Dictionary<int, double>();
        foreach (var (known, postings) in _words)
        {
            var closeness = known == word ? 1 : IsOtherEnding(known, word) ? OtherEndingWeight : 0;
            foreach (var posting in closeness > 0 ? postings : [])
            {
                found[posting.Entry] = Math.Max(found.GetValueOrDefault(posting.Entry), posting.Weight * closeness);
            }
        }

        var rarity = Math.Log(1 + ((_entries.Count - found.Count + 0.5) / (found.Count + 0.5)));
        return found.ToDictionary(f => f.Key, f =>
        {
            var entry = _entries[f.Key];
            var length = 0.5 + (0.5 * entry.Length / _averageLength);
            var page = entry.File.Source.StartsWith("handbook/", StringComparison.Ordinal) ? HandbookPageWeight : 1;
            return rarity * page * f.Value * 2.2 / (f.Value + (1.2 * length));
        });
    }

    private static bool IsPhrase(Entry entry, List<string> words) =>
        words.Count > 1 && entry.Phrases.Exists(phrase => words.TrueForAll(w => Array.Exists(phrase, p => p == w || IsOtherEnding(p, w))));

    /// <summary>One word is the other with an ending: <c>key</c> and <c>keys</c>, <c>nyckel</c> and <c>nyckeln</c>.</summary>
    private static bool IsOtherEnding(string a, string b)
    {
        var (shorter, longer) = a.Length < b.Length ? (a, b) : (b, a);
        var ending = longer.Length - shorter.Length;
        return shorter.Length >= 3 && ending <= (shorter.Length > 3 ? 3 : 1) && longer.StartsWith(shorter, StringComparison.Ordinal);
    }

    private static string Excerpt(string text, List<string> words)
    {
        if (text.Length <= ExcerptLength)
        {
            return text;
        }

        var match = Word().Matches(text).FirstOrDefault(m => words.Exists(w => m.Value.ToLowerInvariant() is var found && (found == w || IsOtherEnding(found, w))));
        var from = match is null || match.Index < ExcerptLength / 2 ? 0 : text.IndexOf(' ', Math.Min(match.Index, text.Length - ExcerptLength) - (ExcerptLength / 3)) + 1;
        var to = Math.Min(text.Length, from + ExcerptLength);
        to = to < text.Length && text.LastIndexOf(' ', to) is var space && space > from ? space : to;
        return (from > 0 ? "… " : "") + text[from..to].Trim() + (to < text.Length ? " …" : "");
    }

    private static IEnumerable<string> Words(string text) => Word().Matches(text).Select(m => m.Value.ToLowerInvariant());

    /// <summary>The words, and the parts of a name with underscores: "budget exceeded" finds <c>budget_exceeded</c>.</summary>
    private static IEnumerable<string> WordsAndParts(string text) =>
        Words(text).SelectMany(w => w.Contains('_', StringComparison.Ordinal) ? w.Split('_').Prepend(w) : [w]);

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:_[\p{L}\p{N}]+)*")]
    private static partial Regex Word();

    private sealed record Entry(int Order, HandbookFile File, HandbookSection Section, int Length, List<string[]> Phrases);

    private readonly record struct Posting(int Entry, double Weight);
}

using System.Text;
using System.Text.RegularExpressions;

namespace Fors.AdminApi.Handbook;

/// <summary>
/// The text from one heading to the next, without marks. <c>Anchor</c> is null for the page's beginning.
/// </summary>
public sealed record HandbookSection(string Heading, string? Anchor, string Text);

/// <summary>A page of the handbook or of docs/, read as Help shows it.</summary>
public sealed partial record HandbookPage(string Markdown, string? Title, IReadOnlyList<string> Also, IReadOnlyList<HandbookSection> Sections)
{
    public static HandbookPage Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var markdown = text.ReplaceLineEndings("\n");
        var lines = markdown.Split('\n');
        var end = lines[0] == "---" ? Array.IndexOf(lines, "---", 1) : -1;
        IReadOnlyList<string> also = [];
        if (lines.Take(Math.Max(end, 0)).FirstOrDefault(l => l.StartsWith("also: [", StringComparison.Ordinal)) is { } words)
        {
            also = words["also: [".Length..].TrimEnd().TrimEnd(']').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        var (title, sections) = Sectioned(lines.Skip(end + 1));
        return new HandbookPage(markdown, title, also, sections);
    }

    private static (string? Title, List<HandbookSection> Sections) Sectioned(IEnumerable<string> lines)
    {
        string? title = null, fence = null, heading = null, anchor = null;
        var sections = new List<HandbookSection>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            if (Fence().Match(line) is { Success: true } mark && (fence is null || fence == mark.Groups[1].Value))
            {
                fence = fence is null ? mark.Groups[1].Value : null;
            }
            else if (fence is null && Heading().Match(line) is { Success: true } match)
            {
                Add();
                heading = Plain(match.Groups[2].Value);
                anchor = Anchor(match.Groups[2].Value, seen);
                if (title is null)
                {
                    (title, anchor) = (heading, null);
                }
            }
            else
            {
                text.Append(fence is null ? LineMarks().Replace(line, " ") : line).Append(' ');
            }
        }

        Add();
        return (title, sections);

        void Add()
        {
            if (heading is not null)
            {
                sections.Add(new HandbookSection(heading, anchor, Plain(Spaces().Replace(text.ToString(), " "))));
            }

            text.Clear();
        }
    }

    /// <summary>
    /// The heading's anchor as Help, GitHub and the handbook's check make it (<c>slug</c> in scripts/handbook/sources.py,
    /// <c>headingSlug</c> in the admin UI): a repeated one gets a number.
    /// </summary>
    private static string Anchor(string heading, Dictionary<string, int> seen)
    {
        var text = LinkText().Replace(Tag().Replace(heading, ""), "$1").Replace("`", "", StringComparison.Ordinal).Replace("*", "", StringComparison.Ordinal);
        var slug = string.Concat(text.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-')).Trim().Replace(' ', '-');
        var count = seen.GetValueOrDefault(slug);
        seen[slug] = count + 1;
        return count == 0 ? slug : $"{slug}-{count}";
    }

    private static string Plain(string text) =>
        Marks().Replace(LinkText().Replace(AnchorTag().Replace(text, ""), "$1"), m => m.Groups[1].Value).Trim();

    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*(```|~~~)")]
    private static partial Regex Fence();

    [GeneratedRegex(@"!?\[((?:[^\[\]]|\[[^\]]*\])*)\]\([^)]*\)")]
    private static partial Regex LinkText();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex("</?a\\b[^>]*>")]
    private static partial Regex AnchorTag();

    /// <summary>What a line has for its place in a table, a list or a quote.</summary>
    [GeneratedRegex(@"^[\s|:-]+$|^\s*(?:>|[-+*]|\d+\.)\s+|(?<!\\)\|")]
    private static partial Regex LineMarks();

    /// <summary>Emphasis and code marks. An underscore only at a word's edge: names have them inside.</summary>
    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])|[*`]|(?<!\w)_|_(?!\w)")]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

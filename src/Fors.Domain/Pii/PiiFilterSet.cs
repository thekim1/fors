using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fors.Domain.Pii;

public enum PiiFilterMode
{
    /// <summary>A match is personal data: the key's PII policy applies.</summary>
    Detect = 0,

    /// <summary>A match is counted, so it shows in the PII incidents, and nothing else happens. For trying a filter out.</summary>
    RecordOnly = 1,
}

/// <summary>An administrator's own kind of personal data: what matches <paramref name="Pattern"/>, a regular expression, ignoring case.</summary>
/// <param name="Name">Names it in incidents and errors: <see cref="PiiFilterSet.NameError"/>.</param>
/// <param name="Placeholder">What a match is replaced with when the policy is Redact, without the brackets.</param>
public sealed record PiiFilter(string Name, string Pattern, string Placeholder, PiiFilterMode Mode = PiiFilterMode.Detect);

/// <summary>
/// The administrators' additions to <see cref="PiiDetector"/>, compiled: their own filters, and email addresses and phone numbers
/// that are not to be flagged. Made when the configuration is loaded and shared by all requests, so a request only pays for
/// matching. That is linear in the text (<see cref="RegexOptions.NonBacktracking"/>), and <see cref="FindTooSlow"/> tells the admin
/// API which filters are still too slow to accept.
/// </summary>
public sealed partial class PiiFilterSet
{
    public const int MaxFilters = 50;
    public const int MaxExceptions = 200;
    public const int MaxNameLength = 30;
    public const int MaxPatternLength = 200;
    public const int MaxExceptionLength = 254;

    /// <summary>
    /// What all filters together may take for a text of 64 000 characters. One that starts with fixed text takes about 0.05 ms,
    /// one that starts with any digit or letter 0.5 to 1.5 ms, one with a wide gap 4 ms and more.
    /// </summary>
    public static readonly TimeSpan MaxTime = TimeSpan.FromMilliseconds(3);

    /// <summary>
    /// What one filter may take for the first such text after the configuration changed, when the matcher builds its states: an
    /// ordinary one takes 1 to 8 ms, one that keeps track of many possible matches at once 50 ms and more.
    /// </summary>
    private static readonly TimeSpan MaxFirstTime = TimeSpan.FromMilliseconds(40);

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    public static PiiFilterSet Empty { get; } = new([], []);

    private readonly (PiiFilter Filter, Regex Regex)[] _filters;
    private readonly HashSet<string> _exceptions;

    private PiiFilterSet(IReadOnlyList<PiiFilter> filters, IReadOnlyList<string> exceptions)
    {
        Filters = [.. filters];
        Exceptions = [.. exceptions];
        _exceptions = [.. exceptions.Select(e => ExceptionKey(e.Trim()))];
        var compiled = new List<(PiiFilter, Regex)>(filters.Count);
        var ignored = new List<(string, string)>();
        foreach (var filter in filters)
        {
            if (Compile(filter.Pattern, out var regex) is { } error)
            {
                ignored.Add((filter.Name, error));
            }
            else
            {
                compiled.Add((filter, regex!));
            }
        }

        _filters = [.. compiled];
        Ignored = ignored;
    }

    public IReadOnlyList<PiiFilter> Filters { get; }

    public IReadOnlyList<string> Exceptions { get; }

    /// <summary>Filters that do not compile and why; the admin API refuses them, so only a hand-edited database has any.</summary>
    public IReadOnlyList<(string Name, string Error)> Ignored { get; }

    public bool HasFilters => _filters.Length > 0;

    /// <summary>The set for these settings: <paramref name="current"/> itself when they are the same, so a reload of the configuration compiles nothing.</summary>
    public static PiiFilterSet Create(IReadOnlyList<PiiFilter> filters, IReadOnlyList<string> exceptions, PiiFilterSet? current = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(exceptions);
        if (current is not null && current.Filters.SequenceEqual(filters) && current.Exceptions.SequenceEqual(exceptions, StringComparer.Ordinal))
        {
            return current;
        }

        if (filters.Count == 0 && exceptions.Count == 0)
        {
            return Empty;
        }

        var set = new PiiFilterSet(filters, exceptions);
        // The matcher builds its states as it reads: do that here, not in the first request.
        foreach (var (_, regex) in set._filters)
        {
            _ = Time(regex, WarmUp);
        }

        return set;
    }

    /// <summary>Adds the filters' matches in <paramref name="text"/> (<see cref="PiiDetector.Canonical"/> text).</summary>
    internal void Find(string text, List<PiiMatch> matches)
    {
        foreach (var (filter, regex) in _filters)
        {
            try
            {
                foreach (var m in regex.EnumerateMatches(text))
                {
                    if (m.Length > 0)
                    {
                        matches.Add(new PiiMatch(null, m.Index, m.Length, filter));
                    }
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // Fail closed, as the detector does: the whole text counts.
                matches.Add(new PiiMatch(null, 0, text.Length, filter));
            }
        }
    }

    /// <summary>Whether a found email address or phone number is one that is not to be flagged. Never asked about other kinds.</summary>
    internal bool IsException(PiiCategory category, ReadOnlySpan<char> value)
    {
        if (_exceptions.Count == 0 || category is not (PiiCategory.Email or PiiCategory.Phone))
        {
            return false;
        }

        var key = ExceptionKey(value.ToString());
        return _exceptions.Contains(key) || (key.IndexOf('@', StringComparison.Ordinal) is var at and > 0 && _exceptions.Contains("*" + key[at..]));
    }

    /// <summary>Email addresses in lower case; phone numbers as digits with a leading 0, however they were written.</summary>
    private static string ExceptionKey(string value)
    {
        if (value.Contains('@', StringComparison.Ordinal))
        {
            return value.ToLowerInvariant();
        }

        var digits = string.Concat(value.Where(char.IsAsciiDigit));
        var national = value.StartsWith('+') && digits.StartsWith("46", StringComparison.Ordinal) ? digits[2..]
            : digits.StartsWith("0046", StringComparison.Ordinal) ? digits[4..] : null;
        return national is null ? digits : "0" + national.TrimStart('0');
    }

    /// <summary>Why <paramref name="name"/> cannot be a filter's name; null when it can. It is stored as <c>Name:count</c> in a comma-separated list.</summary>
    public static string? NameError(string? name) =>
        name is null || !NamePattern().IsMatch(name) ? $"Use 1 to {MaxNameLength} letters, digits, spaces, hyphens or underscores, starting with a letter."
        : Enum.TryParse<PiiCategory>(name, ignoreCase: true, out _) ? "This is the name of a built-in kind of personal data. Choose another."
        : null;

    /// <summary>Why <paramref name="placeholder"/> cannot be used; null when it can.</summary>
    public static string? PlaceholderError(string? placeholder) =>
        placeholder is null || !NamePattern().IsMatch(placeholder) ? $"Use 1 to {MaxNameLength} letters, digits, spaces, hyphens or underscores, starting with a letter." : null;

    [GeneratedRegex(@"\A\p{L}[\p{L}0-9 _-]{0,29}\z", RegexOptions.CultureInvariant, 250)]
    private static partial Regex NamePattern();

    /// <summary>Why <paramref name="pattern"/> cannot be a filter; null when it can.</summary>
    public static string? PatternError(string? pattern) => Compile(pattern, out _);

    /// <summary>
    /// Why <paramref name="value"/> cannot be excepted; null when it can: an email address, <c>*@domain</c> or a phone number the
    /// detector finds. So a personnummer never can.
    /// </summary>
    public static string? ExceptionError(string? value)
    {
        value = value?.Trim() ?? "";
        if (value.Length > MaxExceptionLength)
        {
            return $"\"{value[..20]}…\" is too long.";
        }

        var tried = value.StartsWith("*@", StringComparison.Ordinal) ? "a" + value[1..] : value;
        // As it is written, and after a word that says it is a phone number, which a bare landline number needs.
        foreach (var prefix in new[] { "", "tel " })
        {
            if (PiiDetector.Detect(prefix + tried) is [{ Category: PiiCategory.Email or PiiCategory.Phone } match]
                && match.Start == prefix.Length && match.Length == tried.Length)
            {
                return null;
            }
        }

        return $"\"{value}\" is not an email address, *@domain or a Swedish phone number. Nothing else can be excepted.";
    }

    private static string? Compile(string? pattern, out Regex? regex)
    {
        regex = null;
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return "Enter a pattern.";
        }

        if (pattern.Length > MaxPatternLength)
        {
            return $"The pattern is longer than {MaxPatternLength} characters.";
        }

        try
        {
            var compiled = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
            if (compiled.IsMatch(""))
            {
                return "The pattern matches empty text, so it would match everywhere.";
            }

            regex = compiled;
            return null;
        }
        catch (ArgumentException ex)
        {
            return $"Invalid pattern: {ex.Message}";
        }
        catch (NotSupportedException)
        {
            return "The pattern uses something the gateway does not allow because it can be slow: lookaheads, lookbehinds, back references or very large repetitions.";
        }
    }

    /// <summary>
    /// The filter that takes the most time, when <paramref name="filters"/> together take longer than <see cref="MaxTime"/>; null when
    /// they are fast enough. Measured one by one, and stopped as soon as they are over, on text the matcher has not seen: it
    /// remembers what it has, so repeated text flatters it. The best of three counts, so a busy machine does not refuse a good
    /// one. Filters that do not compile are skipped.
    /// </summary>
    public static PiiFilter? FindTooSlow(IReadOnlyList<PiiFilter> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        string[] texts = [SampleText(2), SampleText(3), SampleText(4)];
        var total = TimeSpan.Zero;
        (PiiFilter? Filter, TimeSpan Time) slowest = (null, TimeSpan.Zero);
        foreach (var filter in filters)
        {
            if (Compile(filter.Pattern, out var regex) is not null)
            {
                continue;
            }

            // The first pass, best of two so the runtime's own warm-up does not count, then text the matcher has not seen.
            var first = Time(regex!, WarmUp);
            if (first > MaxFirstTime && Compile(filter.Pattern, out var again) is null)
            {
                first = Time(again!, WarmUp);
            }

            if (first > MaxFirstTime)
            {
                return filter;
            }

            var best = texts.Min(text => Time(regex!, text));
            total += best;
            slowest = best > slowest.Time ? (filter, best) : slowest;
            if (total > MaxTime)
            {
                return slowest.Filter;
            }
        }

        return null;
    }

    /// <summary>How long <paramref name="regex"/> takes for <paramref name="text"/>; when it is stopped, the time it was given.</summary>
    private static TimeSpan Time(Regex regex, string text)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            _ = regex.Count(text);
            return Stopwatch.GetElapsedTime(started);
        }
        catch (RegexMatchTimeoutException)
        {
            return MatchTimeout;
        }
    }

    private static readonly string[] Words =
        ("kommun beslut ärende fastighet byggnad ansökan nämnd handläggare Umeå skola vård elev våning höjd gäller enligt plan avgift "
        + "tillstånd och i på för med som av till den det att ett en KS nr dnr projekt kund tel").Split(' ');

    private static readonly string WarmUp = SampleText(1);

    /// <summary>64 000 characters of words, numbers, dates, times and ids in an order that differs per <paramref name="seed"/>.</summary>
    private static string SampleText(uint seed)
    {
        const int Length = 64_000;
        var state = seed * 2_654_435_761u;
        var text = new StringBuilder(Length + 20);
        while (text.Length < Length)
        {
            _ = Next(12) switch
            {
                < 8 => text.Append(Words[Next(Words.Length)]),
                8 => text.Append(Next(100_000)),
                9 => text.Append(CultureInfo.InvariantCulture, $"2024-{Next(12) + 1:00}-{Next(28) + 1:00}"),
                10 => text.Append(Id(Next(2) == 0 ? 16 : 10)),
                _ => text.Append(CultureInfo.InvariantCulture, $"{Next(24):00}:{Next(60):00}"),
            };
            text.Append(Next(14) == 0 ? ".\n" : " ");
        }

        return text.ToString(0, Length);

        int Next(int below)
        {
            state = (state * 1_664_525u) + 1_013_904_223u;
            return (int)((state >> 8) % (uint)below);
        }

        // 1 to 16 characters of a hash or a long number: every length and mix occurs.
        string Id(int radix)
        {
            Span<char> id = stackalloc char[Next(16) + 1];
            foreach (ref var c in id)
            {
                c = "0123456789abcdef"[Next(radix)];
            }

            return new string(id);
        }
    }
}

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fors.Domain.Pii;

public readonly record struct PiiMatch(PiiCategory Category, int Start, int Length);

/// <summary>
/// Lightweight, deterministic PII detector tuned for Swedish public-sector data. Matches are validated
/// (real calendar dates and, for bare 10-digit personnummer, Luhn; mod-97 for IBAN) to keep false positives low.
/// Pluggable: a future NER/Presidio based detector can implement the same contract.
/// </summary>
public static partial class PiiDetector
{
    [GeneratedRegex(@"(?<![\w.%+-])[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,24}(?![\w])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex EmailRegex();

    // Anchored (\G) and tried only where such a value can start, see Detect.
    [GeneratedRegex(@"\G(?:(?:\+46|0046)[\s-]?\(?0?\)?[\s-]?[1-9]\d{0,2}|0[1-9]\d{0,2})[\s-]?\d{2,3}[\s-]?\d{2}[\s-]?\d{2,3}(?![\d])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PhoneAt();

    [GeneratedRegex(@"\G[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,3})?(?![A-Za-z0-9])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex IbanAt();

    /// <summary>
    /// The form of <paramref name="text"/> the patterns run on: Unicode compatibility forms folded (NFKC: full-width digits,
    /// no-break spaces), other decimal digits (Arabic-Indic, Devanagari, ...) made ASCII, invisible format characters
    /// (zero-width space, soft hyphen, word joiner) removed and dashes made '-'. Without it a personnummer in full-width
    /// digits or with a zero-width space inside would pass unnoticed. Match positions and redaction refer to this form.
    /// Text that needs none of it (ASCII, or ordinary Swedish prose) is returned as it is, without allocating.
    /// </summary>
    public static string Canonical(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // Two vectorised scans decide; in Latin-1 only a few characters fold (Swedish å, ä, ö never do), above it each candidate
        // is classified. Those of ordinary text (no-break space, long dash, m²) are replaced one for one; normalising
        // (an ICU call and two copies of the text) runs only for the others.
        var span = text.AsSpan();
        var fold = span.ContainsAny(Latin1MayFold);
        var normalize = span.ContainsAny('\u00AD', '\u00BC', '\u00BD') || span.Contains('\u00BE');
        for (var next = NextAboveLatin1(span, 0); !normalize && next >= 0; next = NextAboveLatin1(span, next + 1))
        {
            if (MayFold(span[next]))
            {
                fold = true;
                normalize = Replacement(span[next]) == span[next];
            }
        }

        if (!fold && !normalize)
        {
            return text;
        }

        if (!normalize)
        {
            return string.Create(text.Length, text, static (copy, original) =>
            {
                original.CopyTo(copy);
                for (var rest = copy; rest.IndexOfAny(Latin1MayFold) is var next and >= 0; rest = rest[(next + 1)..])
                {
                    rest[next] = Replacement(rest[next]);
                }

                for (var next = NextAboveLatin1(copy, 0); next >= 0; next = NextAboveLatin1(copy, next + 1))
                {
                    copy[next] = Replacement(copy[next]);
                }
            });
        }

        var folded = text.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(folded.Length);
        foreach (var c in folded)
        {
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Format:
                    break;
                case UnicodeCategory.DashPunctuation:
                    sb.Append('-');
                    break;
                case UnicodeCategory.DecimalDigitNumber when c > '9':
                    sb.Append((char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)));
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>No-break space, soft hyphen, superscript digits and vulgar fractions: the Latin-1 characters that fold.</summary>
    private static readonly SearchValues<char> Latin1MayFold = SearchValues.Create("\u00A0\u00AD\u00B2\u00B3\u00B9\u00BC\u00BD\u00BE");

    private static int NextAboveLatin1(ReadOnlySpan<char> text, int from)
    {
        var next = text[from..].IndexOfAnyExceptInRange('\0', '\u00FF');
        return next < 0 ? -1 : from + next;
    }

    /// <summary>The one character <paramref name="c"/> folds into; <paramref name="c"/> itself when it does not fold or needs normalising.</summary>
    private static char Replacement(char c) => c switch
    {
        '\u00B9' => '1',
        '\u00B2' => '2',
        '\u00B3' => '3',
        >= '\uFF00' and <= '\uFFEF' => c,
        _ => CharUnicodeInfo.GetUnicodeCategory(c) switch
        {
            UnicodeCategory.SpaceSeparator => ' ',
            UnicodeCategory.DashPunctuation => '-',
            UnicodeCategory.DecimalDigitNumber => (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)),
            _ => c,
        },
    };

    private static bool MayFold(char c) => c is >= '\uFF00' and <= '\uFFEF' || CharUnicodeInfo.GetUnicodeCategory(c) is
        UnicodeCategory.Format or UnicodeCategory.DashPunctuation or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber or
        UnicodeCategory.SpaceSeparator or UnicodeCategory.Surrogate;

    /// <summary>
    /// Matches in <paramref name="text"/>, which must be <see cref="Canonical"/> text: only ASCII digits count as digits.
    /// One pass over the runs of digits: a run's length and neighbours decide which kinds of value can start there, so most
    /// numbers in ordinary text cost a comparison and no regular expression.
    /// </summary>
    public static IReadOnlyList<PiiMatch> Detect(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        // Personnummer, IBAN and phone numbers all need a digit and an e-mail address needs '@': two vectorised scans let
        // most prose skip everything below.
        var firstDigit = text.AsSpan().IndexOfAnyInRange('0', '9');
        var hasAt = text.Contains('@', StringComparison.Ordinal);
        if (firstDigit < 0 && !hasAt)
        {
            return [];
        }

        // By kind: when two overlap, a personnummer wins over an IBAN, that over an e-mail address and that over a phone number.
        List<PiiMatch>? people = null, ibans = null, phones = null;
        var matches = new List<PiiMatch>();
        try
        {
            if (firstDigit >= 0)
            {
                ScanNumbers(text, firstDigit, ref people, ref ibans, ref phones);
            }

            AddAll(matches, people);
            AddAll(matches, ibans);
            if (hasAt)
            {
                foreach (var m in EmailRegex().EnumerateMatches(text))
                {
                    Add(matches, new PiiMatch(PiiCategory.Email, m.Index, m.Length));
                }
            }

            AddAll(matches, phones);
        }
        catch (RegexMatchTimeoutException)
        {
            // Fail closed: treat pathological input as containing PII so policies (block/reroute) apply.
            return [new PiiMatch(PiiCategory.Personnummer, 0, 0)];
        }

        matches.Sort((a, b) => a.Start.CompareTo(b.Start));
        return matches;
    }

    private static void ScanNumbers(string text, int start, ref List<PiiMatch>? people, ref List<PiiMatch>? ibans, ref List<PiiMatch>? phones)
    {
        var span = text.AsSpan();
        int personEnd = 0, ibanEnd = 0, phoneEnd = 0; // where the previous candidate of each kind ended: the next starts after it
        while (true)
        {
            var length = span[start..].IndexOfAnyExceptInRange('0', '9');
            var end = length < 0 ? span.Length : start + length;
            var before = start > 0 ? span[start - 1] : ' ';

            if (start >= personEnd && PersonnummerLength(span[start..], end - start) is var person and > 0)
            {
                personEnd = start + person;
                if (ClassifyPersonnummer(span.Slice(start, person)) is { } category)
                {
                    (people ??= []).Add(new PiiMatch(category, start, person));
                }
            }

            // SE45 5000...: exactly two capitals before the check digits.
            if (char.IsAsciiLetterUpper(before) && start - 2 >= ibanEnd && char.IsAsciiLetterUpper(span[start - 2])
                && (start == 2 || !char.IsAsciiLetterOrDigit(span[start - 3])) && MatchAt(IbanAt(), text, start - 2) is var iban and > 0)
            {
                ibanEnd = start - 2 + iban;
                if (IsValidIban(text.Substring(start - 2, iban)))
                {
                    (ibans ??= []).Add(new PiiMatch(PiiCategory.Iban, start - 2, iban));
                }
            }

            // +46 or 0...
            var phoneStart = before == '+' ? start - 1 : start;
            if (phoneStart >= phoneEnd && StartsPhone(span, start, before) && MatchAt(PhoneAt(), text, phoneStart) is var phone and > 0)
            {
                phoneEnd = phoneStart + phone;
                if (CountDigits(span.Slice(phoneStart, phone)) is >= 8 and <= 13)
                {
                    (phones ??= []).Add(new PiiMatch(PiiCategory.Phone, phoneStart, phone));
                }
            }

            var next = span[end..].IndexOfAnyInRange('0', '9');
            if (next < 0)
            {
                return;
            }

            start = end + next;
        }
    }

    private static bool StartsPhone(ReadOnlySpan<char> text, int start, char before) => before == '+'
        ? text[start] == '4' && (start < 2 || !(text[start - 2] == '+' || char.IsAsciiDigit(text[start - 2])))
        : text[start] == '0';

    private static int MatchAt(Regex anchored, string text, int start)
    {
        foreach (var m in anchored.EnumerateMatches(text, start))
        {
            return m.Length;
        }

        return 0;
    }

    private static int CountDigits(ReadOnlySpan<char> value)
    {
        var digits = 0;
        foreach (var c in value)
        {
            digits += char.IsAsciiDigit(c) ? 1 : 0;
        }

        return digits;
    }

    /// <summary>
    /// The length of the personnummer shape <paramref name="text"/> starts with, whatever its digits say; 0 when it has none.
    /// <paramref name="run"/> is the number of digits it starts with: 10 or 12, or 6 or 8 followed by <c>-</c>, <c>+</c> or a
    /// space and exactly four more.
    /// </summary>
    private static int PersonnummerLength(ReadOnlySpan<char> text, int run)
    {
        if (run is 8 or 12 && text[..2] is not ("18" or "19" or "20"))
        {
            return 0;
        }

        return run switch
        {
            10 or 12 => run,
            6 or 8 when text.Length >= run + 5 && text[run] is '-' or '+' or ' '
                && !text.Slice(run + 1, 4).ContainsAnyExceptInRange('0', '9')
                && (text.Length == run + 5 || !char.IsAsciiDigit(text[run + 5])) => run + 5,
            _ => 0,
        };
    }

    public static string Redact(string text, IReadOnlyList<PiiMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(matches);
        if (matches.Count == 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        var pos = 0;
        foreach (var m in matches.OrderBy(m => m.Start))
        {
            if (m.Start < pos || m.Length == 0)
            {
                continue;
            }

            sb.Append(text, pos, m.Start - pos).Append(Placeholder(m.Category));
            pos = m.Start + m.Length;
        }

        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    public static string Placeholder(PiiCategory category) => category switch
    {
        PiiCategory.Personnummer => "[PERSONNUMMER]",
        PiiCategory.Samordningsnummer => "[SAMORDNINGSNUMMER]",
        PiiCategory.Email => "[E-POST]",
        PiiCategory.Phone => "[TELEFON]",
        PiiCategory.Iban => "[IBAN]",
        _ => "[PII]",
    };

    private static void AddAll(List<PiiMatch> matches, List<PiiMatch>? candidates)
    {
        foreach (var candidate in candidates ?? [])
        {
            Add(matches, candidate);
        }
    }

    private static void Add(List<PiiMatch> matches, PiiMatch candidate)
    {
        foreach (var existing in matches)
        {
            if (candidate.Start < existing.Start + existing.Length && existing.Start < candidate.Start + candidate.Length)
            {
                return; // overlaps a higher-confidence match already found
            }
        }

        matches.Add(candidate);
    }

    /// <summary>The category of a value with a personnummer's shape (<see cref="PersonnummerLength"/>), or null when it is none.</summary>
    private static PiiCategory? ClassifyPersonnummer(ReadOnlySpan<char> value)
    {
        Span<char> digits = stackalloc char[12];
        var count = 0;
        foreach (var c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                digits[count++] = c;
            }
        }

        var hasCentury = count == 12;
        var hasSeparator = value.Length > count;
        var ten = digits[(count - 10)..count];

        // A century (12 digits) or a separator makes the shape unmistakable, so the check digit is not required: people
        // paste made-up or mistyped numbers and those must be caught too. A bare 10-digit number without separator is
        // ambiguous (0701234567 is a mobile number), so it also needs a valid Luhn check digit.
        if (!hasCentury && !hasSeparator && !LuhnValid(ten))
        {
            return null;
        }

        var yy = TwoDigits(ten);
        var mm = TwoDigits(ten[2..]);
        var dd = TwoDigits(ten[4..]);
        var category = PiiCategory.Personnummer;
        if (dd > 60)
        {
            dd -= 60;
            category = PiiCategory.Samordningsnummer;
        }

        if (mm is < 1 or > 12 || dd < 1)
        {
            return null;
        }

        var validDate = hasCentury
            ? dd <= DateTime.DaysInMonth((TwoDigits(digits) * 100) + yy, mm)
            : dd <= DateTime.DaysInMonth(1900 + yy, mm) || dd <= DateTime.DaysInMonth(2000 + yy, mm);
        return validDate ? category : null;
    }

    private static int TwoDigits(ReadOnlySpan<char> digits) => ((digits[0] - '0') * 10) + digits[1] - '0';

    internal static bool LuhnValid(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[i] - '0';
            if (i % 2 == digits.Length % 2)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
        }

        return sum % 10 == 0;
    }

    internal static bool IsValidIban(string value)
    {
        var iban = value.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (iban.Length is < 15 or > 34)
        {
            return false;
        }

        var rearranged = string.Concat(iban.AsSpan(4), iban.AsSpan(0, 4));
        var remainder = 0;
        foreach (var ch in rearranged)
        {
            int value2;
            if (char.IsAsciiDigit(ch))
            {
                value2 = ch - '0';
                remainder = ((remainder * 10) + value2) % 97;
            }
            else if (char.IsAsciiLetterUpper(ch))
            {
                value2 = ch - 'A' + 10;
                remainder = ((remainder * 100) + value2) % 97;
            }
            else
            {
                return false;
            }
        }

        return remainder == 1;
    }
}

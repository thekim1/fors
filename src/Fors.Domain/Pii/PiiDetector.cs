using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fors.Domain.Pii;

/// <summary>A value found: of a built-in <paramref name="Category"/>, or by an administrator's <paramref name="Filter"/>.</summary>
public readonly record struct PiiMatch(PiiCategory? Category, int Start, int Length, PiiFilter? Filter = null, PiiHints Hints = PiiHints.None)
{
    /// <summary>Counted only: the text is sent on as if this had not been found.</summary>
    public bool RecordOnly => Filter?.Mode == PiiFilterMode.RecordOnly;
}

/// <summary>
/// Lightweight, deterministic PII detector tuned for Swedish public-sector data. A personnummer is never given up to avoid a
/// false positive: the usual forms count whatever the check digit. Other kinds of value must look like one where they stand
/// (a date, a decimal, part of a longer id is not a phone number).
/// </summary>
public static partial class PiiDetector
{
    [GeneratedRegex(@"(?<![\w.%+-])[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,24}(?![\w])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex EmailRegex();

    // Anchored (\G) and tried only where such a value can start, see Detect.
    // Area codes have three or four digits, except 08; 07 is for mobile numbers written in pairs. Then groups of two or three.
    [GeneratedRegex(@"\G(?:(?:\+46|0046)[ -]?\(?0?\)?[ -]?[1-9]\d{0,2}|0(?:[1-9]\d{1,2}|[78]))\)?[ /-]?\d{2,3}(?:[ -]?\d{2,3}){1,3}(?![\d])", RegexOptions.CultureInvariant, 250)]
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
                case var _ when c is '\u2212' or '\u2043' or '\u02D7':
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
        '\u2212' or '\u2043' or '\u02D7' => '-', // minus sign, hyphen bullet, modifier minus: not dashes to Unicode
        >= '\uFF00' and <= '\uFFEF' => c,
        _ => CharUnicodeInfo.GetUnicodeCategory(c) switch
        {
            UnicodeCategory.SpaceSeparator => ' ',
            UnicodeCategory.DashPunctuation => '-',
            UnicodeCategory.DecimalDigitNumber => (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)),
            _ => c,
        },
    };

    private static bool MayFold(char c) => c is >= '\uFF00' and <= '\uFFEF' or '\u2212' or '\u2043' or '\u02D7' || CharUnicodeInfo.GetUnicodeCategory(c) is
        UnicodeCategory.Format or UnicodeCategory.DashPunctuation or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber or
        UnicodeCategory.SpaceSeparator or UnicodeCategory.Surrogate;

    /// <summary>
    /// Matches in <paramref name="text"/>, which must be <see cref="Canonical"/> text: only ASCII digits count as digits.
    /// One pass over the runs of digits: a run's length and neighbours decide which kinds of value can start there, so most
    /// numbers in ordinary text cost a comparison and no regular expression.
    /// </summary>
    /// <param name="labelled">The text is the value of something called a personnummer (a field's name): see <see cref="Labels"/>.</param>
    /// <param name="filters">The administrators' own filters and exceptions.</param>
    public static IReadOnlyList<PiiMatch> Detect(string? text, bool labelled = false, PiiFilterSet? filters = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var matches = DetectBuiltIn(text, labelled);
        if (filters is null || ReferenceEquals(filters, PiiFilterSet.Empty))
        {
            return matches;
        }

        // An exception never hides a personnummer or an IBAN, nor what a filter of their own finds.
        matches.RemoveAll(m => m.Category is { } category && filters.IsException(category, text.AsSpan(m.Start, m.Length)));
        filters.Find(text, matches);
        matches.Sort((a, b) => a.Start.CompareTo(b.Start));
        return matches;
    }

    private static List<PiiMatch> DetectBuiltIn(string text, bool labelled)
    {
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
                ScanNumbers(text, firstDigit, labelled, ref people, ref ibans, ref phones);
            }

            AddAll(matches, people);
            AddAll(matches, ibans);
            if (hasAt)
            {
                foreach (var m in EmailRegex().EnumerateMatches(text))
                {
                    if (IsEmail(text.AsSpan(m.Index, m.Length)))
                    {
                        Add(matches, new PiiMatch(PiiCategory.Email, m.Index, m.Length, Hints: EmailHints(text.AsSpan(m.Index, m.Length))));
                    }
                }
            }

            AddAll(matches, phones);
        }
        catch (RegexMatchTimeoutException)
        {
            // Fail closed: treat pathological input as containing PII, all of it, so block, reroute and redact all apply.
            return [new PiiMatch(PiiCategory.Personnummer, 0, text.Length, Hints: PiiHints.CheckTimedOut)];
        }

        matches.Sort((a, b) => a.Start.CompareTo(b.Start));
        return matches;
    }

    private static void ScanNumbers(string text, int start, bool labelled, ref List<PiiMatch>? people, ref List<PiiMatch>? ibans, ref List<PiiMatch>? phones)
    {
        var span = text.AsSpan();
        int personEnd = 0, ibanEnd = 0, phoneEnd = 0; // where the previous candidate of each kind ended: the next starts after it
        while (true)
        {
            var length = span[start..].IndexOfAnyExceptInRange('0', '9');
            var end = length < 0 ? span.Length : start + length;
            var before = start > 0 ? span[start - 1] : ' ';

            if (FindPersonnummer(text, start, end - start, labelled, out var form) is { } person)
            {
                if (start >= personEnd)
                {
                    (people ??= []).Add(person);
                    personEnd = start + person.Length;
                }
                else if (form == Form.Usual && start + person.Length > personEnd)
                {
                    // An unusual form ran into this one ("54 10 651003+6276"): one match over both, so no digit is left out.
                    var first = people![^1];
                    personEnd = start + person.Length;
                    people[^1] = person with { Start = first.Start, Length = personEnd - first.Start, Hints = person.Hints | first.Hints };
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
                if (IsPhone(span, phoneStart, phone))
                {
                    (phones ??= []).Add(new PiiMatch(PiiCategory.Phone, phoneStart, phone, Hints: PhoneHints(span.Slice(phoneStart, phone))));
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

    /// <summary>Names for a personnummer in text and in field names. Right before a number they settle what it is.</summary>
    private static readonly SearchValues<string> Labels = SearchValues.Create(
        ["personnummer", "personnr", "persnr", "pers.nr", "pers nr", "person-nr", "person nr", "pnr", "samordningsnummer", "samordningsnr", "samordn.nr",
            "identity number", "personal number", "personal id"],
        StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a field called <paramref name="name"/> holds a personnummer (<c>pnr</c>, <c>personal_identity_number</c>).</summary>
    public static bool IsPersonnummerLabel(string? name) =>
        name is { Length: > 0 and <= 100 } && LabelEnd(name.Replace('_', ' ')) >= 0;

    /// <summary>How sure the way a number is written makes it: what else is needed to call it a personnummer.</summary>
    private enum Form
    {
        /// <summary>YYMMDD-NNNN (also with blanks around the hyphen), YYMMDD+NNNN, YYMMDD NNNN, all with an optional century, and YYYYMMDDNNNN: always one, if the date exists.</summary>
        Usual,

        /// <summary>Bare ten digits, 1990-01-01-1234, 19900101_1234...: with a right check digit or a label.</summary>
        Unusual,
    }

    /// <summary>The personnummer starting at <paramref name="start"/>, where a run of <paramref name="run"/> digits starts; null when there is none.</summary>
    private static PiiMatch? FindPersonnummer(string text, int start, int run, bool labelled, out Form form)
    {
        Span<char> digits = stackalloc char[12];
        if (!TryReadPersonnummer(text.AsSpan(start), run, digits, out var count, out var length, out form))
        {
            return null;
        }

        // The usual forms are not checked against the check digit: people paste made-up and mistyped numbers, and those must be
        // caught too. The others also occur as times, amounts and references: 0701234567 is a mobile number.
        digits = digits[..count];
        var category = PersonCategory(digits);
        if (category is not null)
        {
            var valid = LuhnValid(digits[^10..]);
            var named = labelled || LabelBefore(text, start, adjacent: false);
            return form == Form.Usual || valid || named
                ? new PiiMatch(category.Value, start, length, Hints: PersonHints(digits, valid, named))
                : null;
        }

        // No such date: a mistyped personnummer only when the text says so right before it.
        return labelled || LabelBefore(text, start, adjacent: true)
            ? new PiiMatch(PiiCategory.Personnummer, start, length, Hints: PiiHints.NoSuchDate | PiiHints.Labelled)
            : null;
    }

    private static PiiHints PersonHints(ReadOnlySpan<char> digits, bool valid, bool named)
    {
        var hints = (valid ? PiiHints.CheckDigitRight : PiiHints.CheckDigitWrong) | (named ? PiiHints.Labelled : PiiHints.None);
        // 20240315-1430 or 240315-1430: a year from 2015 to 2045 and a time of day. Whatever the check digit: one in ten has a right one.
        var recent = (digits.Length == 10 || digits[..2] is "20") && TwoDigits(digits[^10..]) is >= 15 and <= 45;
        return !named && recent && TwoDigits(digits[^4..]) < 24 && TwoDigits(digits[^2..]) < 60 ? hints | PiiHints.MaybeTimestamp : hints;
    }

    private static PiiHints PhoneHints(ReadOnlySpan<char> value)
    {
        // The first digit after the country code and the leading zero: 7 is a mobile number.
        var rest = value.StartsWith("0046") ? value[4..] : value[0] == '+' ? value[3..] : value;
        var first = rest.IndexOfAnyInRange('1', '9');
        return (first >= 0 && rest[first] == '7' ? PiiHints.MobileNumber : PiiHints.LandlineNumber)
            | (value.ContainsAny(' ', '-', '/') || value.ContainsAny('(', ')') ? PiiHints.None : PiiHints.PhoneDigitsOnly);
    }

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> SharedMailboxes = new HashSet<string>(
        ["info", "kontakt", "contact", "kontaktcenter", "kundtjanst", "kundservice", "medborgarservice", "servicecenter", "support", "helpdesk", "registrator",
            "diarium", "kommun", "kommunen", "reception", "vaxel", "post", "mail", "office", "admin", "administrator", "webmaster", "postmaster", "abuse", "security",
            "press", "faktura", "invoice", "billing", "sales", "noreply", "no-reply", "donotreply", "do-not-reply", "notifications", "dataskyddsombud", "dso", "dpo"],
        StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    private static PiiHints EmailHints(ReadOnlySpan<char> value)
    {
        var at = value.IndexOf('@');
        var domain = value[(at + 1)..];
        return (SharedMailboxes.Contains(value[..at]) ? PiiHints.SharedMailbox : PiiHints.None)
            | (IsReserved(domain) ? PiiHints.TestOrInternalAddress : PiiHints.None);

        static bool IsReserved(ReadOnlySpan<char> domain)
        {
            foreach (var reserved in (ReadOnlySpan<string>)["example.com", "example.org", "example.net", "example", "test", "invalid", "localhost", "local", "internal", "lan"])
            {
                if (domain.EndsWith(reserved, StringComparison.OrdinalIgnoreCase) && (domain.Length == reserved.Length || domain[^(reserved.Length + 1)] == '.'))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Reads a birth date and four digits, however they are separated, and nothing about whether the date exists.</summary>
    private static bool TryReadPersonnummer(ReadOnlySpan<char> text, int run, Span<char> digits, out int count, out int length, out Form form)
    {
        (count, length, form) = (0, 0, Form.Usual);
        if (run is not (2 or 4 or 6 or 8 or 10 or 12) || (run is 4 or 8 or 12 && text[..2] is not ("18" or "19" or "20")))
        {
            return false;
        }

        text[..run].CopyTo(digits);
        count = length = run;
        if (run is 10 or 12)
        {
            form = run == 10 ? Form.Unusual : Form.Usual;
            return true;
        }

        if (run is 2 or 4)
        {
            // 1990-01-01, 90 01 01, 1990/01/01: the same separator twice, two digits after each.
            if (text.Length < run + 6 || text[run] is not ('-' or ' ' or '/' or '.') || text[run + 3] != text[run]
                || !IsDigits(text.Slice(run + 1, 2)) || !IsDigits(text.Slice(run + 4, 2)))
            {
                return false;
            }

            text.Slice(run + 1, 2).CopyTo(digits[run..]);
            text.Slice(run + 4, 2).CopyTo(digits[(run + 2)..]);
            count = run + 4;
            length = run + 6;
            form = Form.Unusual;
        }

        // Between the date and the four digits: '-' or '+' with blanks around it, up to three blanks, '_', '/' or (1990-01-011234) nothing.
        var last = length;
        while (last < text.Length && last - length < 3 && text[last] is ' ' or '\t' or '\n' or '\r')
        {
            last++;
        }

        if (last < text.Length && text[last] is '-' or '+' or '_' or '/')
        {
            last++;
            for (var blanks = 0; last < text.Length && blanks < 3 && text[last] is ' ' or '\t' or '\n' or '\r'; blanks++)
            {
                last++;
            }
        }
        else if (text[length..last].ContainsAny('\n', '\r'))
        {
            return false; // a date at the end of a line and a number on the next
        }

        if (last == length && run is 6 or 8)
        {
            return false;
        }

        if (text.Length < last + 4 || !IsDigits(text.Slice(last, 4)) || (text.Length > last + 4 && char.IsAsciiDigit(text[last + 4])))
        {
            return false;
        }

        if (text[length..last] is not ("-" or "+" or " " or " - " or " -" or "- " or " + "))
        {
            form = Form.Unusual;
        }

        text.Slice(last, 4).CopyTo(digits[count..]);
        count += 4;
        length = last + 4;
        return true;
    }

    private static bool IsDigits(ReadOnlySpan<char> text) => !text.ContainsAnyExceptInRange('0', '9');

    /// <summary>Whether a label (<see cref="Labels"/>) stands in the 40 characters before <paramref name="start"/>; <paramref name="adjacent"/>: with no digit in between.</summary>
    private static bool LabelBefore(string text, int start, bool adjacent)
    {
        var window = text.AsSpan(Math.Max(0, start - 40), Math.Min(40, start));
        var end = LabelEnd(window);
        return end >= 0 && !(adjacent && window[end..].ContainsAnyInRange('0', '9'));
    }

    /// <summary>Where the last label in <paramref name="text"/> ends (roughly: at its first letters); -1 when there is none.</summary>
    private static int LabelEnd(ReadOnlySpan<char> text)
    {
        var end = -1;
        for (var from = 0; from < text.Length && text[from..].IndexOfAny(Labels) is var at and >= 0;)
        {
            var start = from + at;
            from = start + 1;

            // "pnr" is short enough to end other words (skåpnr); the others may be part of a compound.
            if (start == 0 || !char.IsLetter(text[start - 1]) || text[start + 1] is not ('n' or 'N'))
            {
                end = start + 3;
            }
        }

        return end;
    }

    /// <summary>Words that say a bare number is a phone number.</summary>
    private static readonly SearchValues<string> PhoneLabels = SearchValues.Create(
        ["tel", "tfn", "ring", "phone", "mobil", "växel", " nummer", "numret", "fax", "sms", "call", "kontakt", "nås"], StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether what has the shape of a phone number is one where it stands: not a date, a decimal or part of a longer id.</summary>
    private static bool IsPhone(ReadOnlySpan<char> text, int start, int length)
    {
        var value = text.Slice(start, length);
        var count = CountDigits(value);
        if (value[0] == '+' || value.StartsWith("0046"))
        {
            return count is >= 9 and <= 13;
        }

        // 0 and seven to nine digits; mobile numbers always nine.
        if (count is < 8 or > 10 || (value[1] == '7' && !char.IsAsciiDigit(value[2]) && count != 10))
        {
            return false;
        }

        var before = start > 0 ? text[start - 1] : ' ';
        var beforeThat = start > 1 ? text[start - 2] : ' ';
        var after = start + length < text.Length ? text[start + length] : ' ';
        if ((before is '.' or '-' or ':' && char.IsAsciiHexDigit(beforeThat)) // 3.0123456789, 2024-07-31 2040, the end of a GUID
            || (after is '.' or ':' && start + length + 1 < text.Length && char.IsAsciiDigit(text[start + length + 1]))
            || InsideId(text, start, start + length))
        {
            return false;
        }

        // 08-04-2025 is a date.
        if (length == 10 && !char.IsAsciiDigit(value[2]) && value[2] == value[5] && value[6..8] is "19" or "20" && TwoDigits(value[3..]) <= 12)
        {
            return false;
        }

        // Written without any separator only a mobile number is recognisable; 018270040 is an article number as often as not.
        return !IsDigits(value) || (count == 10 && value[1] == '7')
            || text[Math.Max(0, start - 40)..start].IndexOfAny(PhoneLabels) >= 0;
    }

    /// <summary>Whether letters and further digits continue on either side: a hash or another id (9f0701234567ab), unlike tel0701234567.</summary>
    private static bool InsideId(ReadOnlySpan<char> text, int start, int end)
    {
        for (var i = start - 1; i >= 0 && char.IsAsciiLetterOrDigit(text[i]); i--)
        {
            if (char.IsAsciiDigit(text[i]))
            {
                return true;
            }
        }

        for (var i = end; i < text.Length && char.IsAsciiLetterOrDigit(text[i]); i++)
        {
            if (char.IsAsciiDigit(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Not a file (icon@2x.png: none of these is a top-level domain) and not a git server's shared account.</summary>
    private static bool IsEmail(ReadOnlySpan<char> value) =>
        !value.StartsWith("git@", StringComparison.OrdinalIgnoreCase)
        && !(value[(value.LastIndexOf('.') + 1)..] is var ending
            && (ending.Equals("png", StringComparison.OrdinalIgnoreCase) || ending.Equals("jpg", StringComparison.OrdinalIgnoreCase)
                || ending.Equals("jpeg", StringComparison.OrdinalIgnoreCase) || ending.Equals("gif", StringComparison.OrdinalIgnoreCase)
                || ending.Equals("svg", StringComparison.OrdinalIgnoreCase) || ending.Equals("webp", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// <paramref name="text"/> with every match replaced, except those only recorded. Matches that overlap (a filter's and a
    /// built-in one) become one, so nothing of either is left.
    /// </summary>
    public static string Redact(string text, IReadOnlyList<PiiMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(matches);
        var sb = new StringBuilder(text.Length);
        var pos = 0;
        foreach (var m in matches.Where(m => !m.RecordOnly && m.Length > 0).OrderBy(m => m.Start))
        {
            if (m.Start >= pos)
            {
                sb.Append(text, pos, m.Start - pos).Append(Placeholder(m));
            }

            pos = Math.Max(pos, m.Start + m.Length);
        }

        return pos == 0 ? text : sb.Append(text, pos, text.Length - pos).ToString();
    }

    private static string Placeholder(PiiMatch match) => match.Filter is { } filter ? $"[{filter.Placeholder}]" : Placeholder(match.Category!.Value);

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

    /// <summary>Personnummer, samordningsnummer (day + 60), or null when the ten or twelve digits start with no real date.</summary>
    private static PiiCategory? PersonCategory(ReadOnlySpan<char> digits)
    {
        var ten = digits[^10..];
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

        var validDate = digits.Length == 12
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

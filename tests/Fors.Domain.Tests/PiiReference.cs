using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Fors.Domain.Pii;

namespace Fors.Domain.Tests;

/// <summary>
/// The detector as it was up to 0.16: one regular expression per kind of value, run over the whole text. Slower but easier to
/// read, so it is what <see cref="PiiDetector"/>'s single pass is compared with.
/// </summary>
internal static partial class PiiReference
{
    [GeneratedRegex(@"(?<![\d])(?<century>(?:18|19|20))?(?<yy>\d{2})(?<mm>\d{2})(?<dd>\d{2})(?<sep>[-+ ]?)(?<num>\d{3})(?<check>\d)(?![\d])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PersonnummerRegex();

    [GeneratedRegex(@"(?<![\w.%+-])[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,24}(?![\w])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<![\d+])(?:(?:\+46|0046)[\s-]?\(?0?\)?[\s-]?[1-9]\d{0,2}|0[1-9]\d{0,2})[\s-]?\d{2,3}[\s-]?\d{2}[\s-]?\d{2,3}(?![\d])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,3})?(?![A-Za-z0-9])", RegexOptions.CultureInvariant, 250)]
    private static partial Regex IbanRegex();

    /// <summary><see cref="PiiDetector.Canonical"/> without its short cuts: every text is normalised.</summary>
    public static string Canonical(string text)
    {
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

    public static List<PiiMatch> Detect(string text)
    {
        var matches = new List<PiiMatch>();
        foreach (Match m in PersonnummerRegex().Matches(text))
        {
            if (TryClassifyPersonnummer(m) is { } category)
            {
                Add(matches, new PiiMatch(category, m.Index, m.Length));
            }
        }

        foreach (Match m in IbanRegex().Matches(text))
        {
            if (PiiDetector.IsValidIban(m.Value))
            {
                Add(matches, new PiiMatch(PiiCategory.Iban, m.Index, m.Length));
            }
        }

        foreach (Match m in EmailRegex().Matches(text))
        {
            Add(matches, new PiiMatch(PiiCategory.Email, m.Index, m.Length));
        }

        foreach (Match m in PhoneRegex().Matches(text))
        {
            var digits = m.Value.Count(char.IsAsciiDigit);
            if (digits is >= 8 and <= 13)
            {
                Add(matches, new PiiMatch(PiiCategory.Phone, m.Index, m.Length));
            }
        }

        matches.Sort((a, b) => a.Start.CompareTo(b.Start));
        return matches;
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

    private static PiiCategory? TryClassifyPersonnummer(Match m)
    {
        var yy = int.Parse(m.Groups["yy"].ValueSpan, CultureInfo.InvariantCulture);
        var mm = int.Parse(m.Groups["mm"].ValueSpan, CultureInfo.InvariantCulture);
        var dd = int.Parse(m.Groups["dd"].ValueSpan, CultureInfo.InvariantCulture);
        var hasCentury = m.Groups["century"].Success;

        // A century (12 digits) or a separator makes the shape unmistakable, so the check digit is not required: people
        // paste made-up or mistyped numbers and those must be caught too. A bare 10-digit number without separator is
        // ambiguous (0701234567 is a mobile number), so it also needs a valid Luhn check digit.
        if (!hasCentury && m.Groups["sep"].Length == 0)
        {
            Span<char> tenDigits = stackalloc char[10];
            m.Groups["yy"].ValueSpan.CopyTo(tenDigits);
            m.Groups["mm"].ValueSpan.CopyTo(tenDigits[2..]);
            m.Groups["dd"].ValueSpan.CopyTo(tenDigits[4..]);
            m.Groups["num"].ValueSpan.CopyTo(tenDigits[6..]);
            m.Groups["check"].ValueSpan.CopyTo(tenDigits[9..]);
            if (!PiiDetector.LuhnValid(tenDigits))
            {
                return null;
            }
        }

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
            ? dd <= DateTime.DaysInMonth((int.Parse(m.Groups["century"].ValueSpan, CultureInfo.InvariantCulture) * 100) + yy, mm)
            : dd <= DateTime.DaysInMonth(1900 + yy, mm) || dd <= DateTime.DaysInMonth(2000 + yy, mm);
        return validDate ? category : null;
    }
}

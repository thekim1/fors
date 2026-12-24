using System.Globalization;
using Fors.Domain.Pii;

namespace Fors.Domain.Tests;

/// <summary>
/// Whatever is changed in the detector, it must not lose a personnummer: every one the regular expressions in
/// <see cref="PiiReference"/> find is inside a match, so it is redacted whole. It may find more. So for IBANs. Phone numbers and e-mail
/// addresses have stricter rules than the reference; see <see cref="PiiDetectorTests"/>.
/// </summary>
public class PiiReferenceTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Finds_every_personnummer_of_the_reference_in_random_text(int seed)
    {
        // Mostly the characters these values consist of, so shapes meet, overlap and end in the middle of each other.
        const string Characters = "0011234569 -+()SE@.a";
        var random = new Random(seed);
        for (var i = 0; i < 25_000; i++)
        {
            Compare(string.Create(random.Next(1, 40), random, (span, r) =>
            {
                foreach (ref var c in span)
                {
                    c = Characters[r.Next(Characters.Length)];
                }
            }));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Finds_every_personnummer_of_the_reference_among_real_shapes(int seed)
    {
        var random = new Random(seed);
        var found = 0;
        for (var i = 0; i < 25_000; i++)
        {
            var parts = Enumerable.Range(0, random.Next(1, 5)).Select(_ => PiiSamples.Any(random));
            found += Compare(string.Join(random.GetItems(PiiSamples.Between, 1)[0], parts));
        }

        found.ShouldBeGreaterThan(10_000); // the comparison is about values, not about text without any
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Folds_look_alike_characters_like_full_normalisation(int seed)
    {
        // No-break, narrow and em spaces, soft hyphen, zero-width space, dashes, ², ½, full-width 1 and @, Arabic-Indic 3, 𝟗, å.
        string[] pieces = ["\u00A0", "\u202F", "\u2003", "\u00AD", "\u200B", "\u2011", "\u2013", "\u00B2", "\u00BD", "\uFF11", "\uFF20", "\u0663", "\U0001D7D7", "å", "-", " ", "1", "x"];
        var random = new Random(seed);
        for (var i = 0; i < 25_000; i++)
        {
            // Few kinds per text, so the texts that need no normalising occur too.
            var some = random.GetItems(pieces, 3);
            var text = PiiSamples.Any(random) + string.Concat(random.GetItems(some, random.Next(1, 6))) + PiiSamples.Any(random);
            PiiDetector.Canonical(text).ShouldBe(PiiReference.Canonical(text));
        }
    }

    private static int Compare(string text)
    {
        var expected = PiiReference.Detect(text).Where(m => m.Category is not (PiiCategory.Phone or PiiCategory.Email)).ToList();
        var found = PiiDetector.Detect(text);
        foreach (var match in expected)
        {
            if (!found.Any(m => m.Start <= match.Start && m.Start + m.Length >= match.Start + match.Length))
            {
                Assert.Fail($"{match} is not found in \"{text}\"");
            }
        }

        return expected.Count;
    }
}

/// <summary>Random values in the shapes the detector knows, and in shapes that look like them.</summary>
internal static class PiiSamples
{
    public static readonly string[] Between = [" ", ", ", "", "\n", "-", ".", "/", " tel ", "a", "_"];

    public static string Any(Random random) => random.Next(9) switch
    {
        0 or 1 or 2 => Personnummer(random),
        3 => "0" + Digits(random, random.Next(1, 3)) + "-" + Digits(random, 3) + " " + Digits(random, 2) + " " + Digits(random, 2),
        4 => (random.Next(2) == 0 ? "+46" : "0046 (0)") + Digits(random, random.Next(7, 11)),
        5 => "SE45 5000 0000 0583 9825 746" + Digits(random, 1),
        6 => "anna" + Digits(random, 2) + "@umea.se",
        7 => Digits(random, random.Next(1, 16)),
        _ => new DateTime(2020, 1, 1).AddMinutes(random.Next(3_000_000)).ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture),
    };

    /// <summary>A real date (sometimes with the day + 60) and four random digits, so about one check digit in ten is right.</summary>
    public static string Personnummer(Random random)
    {
        var date = new DateTime(1900, 1, 1).AddDays(random.Next(46_000));
        var day = date.Day + (random.Next(4) == 0 ? 60 : 0);
        var year = random.Next(2) == 0 ? date.Year.ToString(CultureInfo.InvariantCulture) : (date.Year % 100).ToString("00", CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"{year}{date.Month:00}{day:00}{random.GetItems(["-", "+", " ", ""], 1)[0]}{Digits(random, 4)}");
    }

    public static string Digits(Random random, int count) =>
        string.Create(count, random, (span, r) =>
        {
            foreach (ref var c in span)
            {
                c = (char)('0' + r.Next(10));
            }
        });
}

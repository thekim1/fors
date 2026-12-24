using System.Text.Json.Nodes;
using Fors.Domain.Entities;
using Fors.Domain.Pii;

namespace Fors.Domain.Tests;

public sealed class PiiHintTests
{
    [Theory]
    [InlineData("ring 19900101-1239", PiiHints.CheckDigitRight)]
    [InlineData("ring 19900101-1234", PiiHints.CheckDigitWrong)] // 12:34, but nobody logs in 1990
    [InlineData("personnummer 900101-1234", PiiHints.CheckDigitWrong | PiiHints.Labelled)]
    [InlineData("pnr 901332-1234", PiiHints.NoSuchDate | PiiHints.Labelled)]
    [InlineData("backup 20240315-1431 klar", PiiHints.CheckDigitWrong | PiiHints.MaybeTimestamp)]
    [InlineData("backup 20240315-1430 klar", PiiHints.CheckDigitRight | PiiHints.MaybeTimestamp)] // right by chance
    [InlineData("backup 240315-1431 klar", PiiHints.CheckDigitWrong | PiiHints.MaybeTimestamp)]
    [InlineData("backup 20240315-1475 klar", PiiHints.CheckDigitWrong)] // no such time
    [InlineData("personnummer 20240315-1431", PiiHints.CheckDigitWrong | PiiHints.Labelled)] // the text says what it is
    [InlineData("070-123 45 67", PiiHints.MobileNumber)]
    [InlineData("0701234567", PiiHints.MobileNumber | PiiHints.PhoneDigitsOnly)]
    [InlineData("+46 70 123 45 67", PiiHints.MobileNumber)]
    [InlineData("+46 (0)90 16 10 00", PiiHints.LandlineNumber)]
    [InlineData("0046 90 161000", PiiHints.LandlineNumber)]
    [InlineData("090-16 10 00", PiiHints.LandlineNumber)]
    [InlineData("anna.svensson@umea.se", PiiHints.None)]
    [InlineData("info@umea.se", PiiHints.SharedMailbox)]
    [InlineData("Registrator@umea.se", PiiHints.SharedMailbox)]
    [InlineData("anna@example.com", PiiHints.TestOrInternalAddress)]
    [InlineData("anna@mail.example.com", PiiHints.TestOrInternalAddress)]
    [InlineData("noreply@server.local", PiiHints.SharedMailbox | PiiHints.TestOrInternalAddress)]
    [InlineData("anna@myexample.com", PiiHints.None)]
    public void A_match_says_what_helps_to_judge_it(string text, PiiHints expected) =>
        PiiDetector.Detect(text).ShouldHaveSingleItem().Hints.ShouldBe(expected);

    [Fact]
    public void A_request_has_the_facts_of_everything_found_in_it()
    {
        var body = JsonNode.Parse("""{"messages":[{"role":"user","content":"19900101-1239, info@umea.se"}],"metadata":{"ref":"090-16 10 00"}}""")!;

        PiiJsonScanner.Scan(body, redact: false).Hints
            .ShouldBe(PiiHints.CheckDigitRight | PiiHints.SharedMailbox | PiiHints.LandlineNumber | PiiHints.InToolData);
        PiiJsonScanner.Scan(JsonNode.Parse("""{"messages":[{"role":"user","content":"Hej"}]}"""), redact: false).Hints.ShouldBe(PiiHints.None);
    }

    /// <summary>What is stored about a finding is a number from a fixed list, so no part of a value can be in it.</summary>
    [Fact]
    public void Nothing_of_a_value_can_be_stored()
    {
        typeof(UsageRecord).GetProperty(nameof(UsageRecord.PiiHints))!.PropertyType.ShouldBe(typeof(PiiHints?));
        Enum.GetUnderlyingType(typeof(PiiHints)).ShouldBe(typeof(int));

        var known = Enum.GetValues<PiiHints>().Aggregate((a, b) => a | b);
        foreach (var text in new[] { "19900101-1239", "070-123 45 67", "anna.svensson@umea.se", "SE45 5000 0000 0583 9825 7466", "pnr 901332-1234" })
        {
            (PiiDetector.Detect(text).ShouldHaveSingleItem().Hints & ~known).ShouldBe(PiiHints.None);
        }
    }
}

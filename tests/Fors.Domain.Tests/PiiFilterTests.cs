using System.Text.Json.Nodes;
using Fors.Domain.Pii;

namespace Fors.Domain.Tests;

public class PiiFilterTests
{
    private static readonly PiiFilter Case = new("Diarienummer", @"\bKS-\d{4}/\d{5}\b", "DIARIENUMMER");
    private static readonly PiiFilter Trial = new("Projekt", @"\bprojekt (falk|örn)\b", "PROJEKT", PiiFilterMode.RecordOnly);

    private static string Redact(string text, PiiFilterSet filters) => PiiDetector.Redact(text, PiiDetector.Detect(text, filters: filters));

    [Fact]
    public void A_filter_finds_and_redacts_beside_the_built_in_kinds()
    {
        var filters = PiiFilterSet.Create([Case], []);

        Redact("Ärende ks-2024/00123 för 900101-1234.", filters).ShouldBe("Ärende [DIARIENUMMER] för [PERSONNUMMER].");
        Redact("Ingen siffra och inget snabel-a: projekt falk", PiiFilterSet.Create([Trial with { Mode = PiiFilterMode.Detect }], [])).ShouldEndWith("[PROJEKT]");
    }

    [Fact]
    public void Overlapping_matches_leave_nothing_of_either()
    {
        var filters = PiiFilterSet.Create([new PiiFilter("Kund", @"kund \d{6}", "KUND"), new PiiFilter("Slut", @"\d{4} bor", "SLUT")], []);

        Redact("Hej kund 900101-1234 bor här", filters).ShouldBe("Hej [KUND] här");
    }

    [Fact]
    public void A_recording_filter_counts_and_changes_nothing()
    {
        var filters = PiiFilterSet.Create([Case, Trial], []);
        var body = JsonNode.Parse("""{"messages":[{"role":"user","content":"Projekt Falk"}]}""")!;
        var before = body.ToJsonString();

        var alone = PiiJsonScanner.Scan(body, redact: true, filters);
        alone.Summary.ShouldBe("Projekt:1");
        alone.OnlyRecorded.ShouldBeTrue();
        body.ToJsonString().ShouldBe(before);
        foreach (var policy in Enum.GetValues<PiiPolicy>())
        {
            PiiJsonScanner.Decide(policy, alone).ShouldBe(PiiDecision.Forward);
        }

        // Together with something that counts, only that is replaced.
        body = JsonNode.Parse("""{"messages":[{"role":"user","content":"Projekt Falk, KS-2024/00123"}]}""")!;
        var both = PiiJsonScanner.Scan(body, redact: true, filters);
        both.Summary.ShouldBe("Diarienummer:1,Projekt:1");
        both.OnlyRecorded.ShouldBeFalse();
        PiiJsonScanner.Decide(PiiPolicy.Block, both).ShouldBe(PiiDecision.Block);
        body["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("Projekt Falk, [DIARIENUMMER]");
    }

    [Fact]
    public void A_filter_also_reads_numbers_in_a_tool_calls_input()
    {
        var filters = PiiFilterSet.Create([new PiiFilter("Anställningsnummer", @"\b77\d{4}\b", "ANST")], []);
        var body = JsonNode.Parse("""{"max_tokens":771234,"metadata":{"employee":771234,"amount":1250}}""")!;

        PiiJsonScanner.Scan(body, redact: true, filters).Summary.ShouldBe("Anställningsnummer:1");
        body.ToJsonString().ShouldBe("""{"max_tokens":771234,"metadata":{"employee":"[ANST]","amount":1250}}""");
    }

    [Theory]
    [InlineData("info@umea.se", "INFO@umea.se", true)]
    [InlineData("info@umea.se", "anna@umea.se", false)]
    [InlineData("*@umea.se", "anna.svensson@umea.se", true)]
    [InlineData("*@umea.se", "anna@skola.umea.se", false)]
    [InlineData("090-16 10 00", "090-161000", true)]
    [InlineData("090-16 10 00", "+46 90 16 10 00", true)]
    [InlineData("+46 (0)90-16 10 00", "090-16 10 00", true)]
    [InlineData("090161000", "0046 90 161000", true)]
    [InlineData("090-16 10 00", "090-16 10 01", false)]
    public void Excepted_addresses_and_numbers_are_not_flagged(string exception, string value, bool excepted)
    {
        PiiFilterSet.ExceptionError(exception).ShouldBeNull();
        PiiDetector.Detect($"Kontakt: {value}.", filters: PiiFilterSet.Create([], [exception])).Count.ShouldBe(excepted ? 0 : 1);
    }

    [Theory]
    [InlineData("19900101-1234")]
    [InlineData("900101-1239")]
    [InlineData("9001011239")]
    [InlineData("SE45 5000 0000 0583 9825 7466")]
    [InlineData("*")]
    [InlineData("*@*")]
    [InlineData("umea.se")]
    [InlineData("info@umea.se, anna@umea.se")]
    [InlineData("")]
    public void Nothing_else_can_be_excepted(string exception)
    {
        PiiFilterSet.ExceptionError(exception).ShouldNotBeNull();

        // And were it stored anyway, it would hide no personnummer.
        PiiDetector.Detect("Hej 19900101-1234 och 9001011239", filters: PiiFilterSet.Create([], [exception])).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("(")]
    [InlineData("")]
    [InlineData("a*")] // matches everywhere
    [InlineData(@"(?<=x)\d+")]
    [InlineData(@"(\d)\1")]
    [InlineData(@"(a{900}){900}")]
    public void Patterns_that_cannot_be_used_are_explained(string pattern)
    {
        PiiFilterSet.PatternError(pattern).ShouldNotBeNullOrWhiteSpace();
        var filters = PiiFilterSet.Create([new PiiFilter("Trasig", pattern, "X"), Case], []);
        filters.Ignored.ShouldHaveSingleItem().Name.ShouldBe("Trasig");
        Redact("KS-2024/00123", filters).ShouldBe("[DIARIENUMMER]"); // the others work
    }

    [Theory]
    [InlineData("Diarienummer", true)]
    [InlineData("KS-ärende 2", true)]
    [InlineData("Personnummer", false)]
    [InlineData("email", false)]
    [InlineData("A,B", false)]
    [InlineData("A:1", false)]
    [InlineData("1A", false)]
    [InlineData("1", false)]
    [InlineData("En alldeles för lång benämning här", false)]
    public void Names_fit_the_stored_summary(string name, bool valid) => (PiiFilterSet.NameError(name) is null).ShouldBe(valid);

    [Fact]
    public void Ordinary_filters_are_fast_enough_and_wide_gaps_are_not()
    {
        var ordinary = Enumerable.Range(0, 10).Select(i => new PiiFilter($"F{i}", $@"\bREF{i}-\d{{4,8}}\b", "X")).Append(Case).Append(Trial).ToList();
        PiiFilterSet.FindTooSlow(ordinary).ShouldBeNull();

        var slow = new PiiFilter("Lucka", @"[a-zåäö].{0,190}\d{9}", "X");
        PiiFilterSet.FindTooSlow([.. ordinary, slow]).ShouldBe(slow);
    }

    [Fact]
    public void Unchanged_settings_keep_the_compiled_set()
    {
        var set = PiiFilterSet.Create([Case], ["info@umea.se"]);

        PiiFilterSet.Create([Case with { }], ["info@umea.se"], set).ShouldBeSameAs(set);
        PiiFilterSet.Create([Case with { Pattern = "x" }], ["info@umea.se"], set).ShouldNotBeSameAs(set);
        PiiFilterSet.Create([Case], [], set).ShouldNotBeSameAs(set);
        PiiFilterSet.Create([], []).ShouldBeSameAs(PiiFilterSet.Empty);
    }

    [Fact]
    public void The_summary_fits_its_column()
    {
        var filters = Enumerable.Range(10, 40).ToDictionary(i => $"Ett ganska långt filternamn {i}", _ => 12_345);
        var result = new PiiScanResult(new Dictionary<PiiCategory, int> { [PiiCategory.Personnummer] = 2 }, filters);

        result.Summary.ShouldNotBeNull().Length.ShouldBeLessThanOrEqualTo(PiiScanResult.MaxSummaryLength);
        result.Summary.ShouldStartWith("Personnummer:2,Ett ganska långt filternamn 10:12345,");
    }

    [Theory]
    [InlineData("Personen 19900101-1234 ringde")]
    [InlineData("900101-1234@umea.se")]
    [InlineData("19900101-1234@umea.se")]
    [InlineData("personnummer: 9001011234@umea.se")]
    [InlineData("070101-1234")] // the digits of the excepted phone number
    [InlineData("pnr 0701011234")]
    [InlineData("KS-900101-1234")]
    [InlineData("900101 - 1234 och 090-16 10 00")]
    public void No_filter_or_exception_hides_a_personnummer(string text)
    {
        var filters = PiiFilterSet.Create(
            [
                new PiiFilter("Siffror", @"[\d -]+", "X", PiiFilterMode.RecordOnly),
                new PiiFilter("Allt", @".+", "Y", PiiFilterMode.RecordOnly),
                new PiiFilter("Prefix", @"KS-\d+", "Z", PiiFilterMode.RecordOnly),
            ],
            ["*@umea.se", "070-101 12 34", "090-16 10 00"]);

        var without = PiiDetector.Detect(text).Where(m => m.Category == PiiCategory.Personnummer).ToList();
        var with = PiiDetector.Detect(text, filters: filters);

        without.ShouldNotBeEmpty();
        with.Where(m => m.Category == PiiCategory.Personnummer).ShouldBe(without);
        PiiDetector.Redact(text, with).ShouldNotContain("1234");

        var body = new System.Text.Json.Nodes.JsonObject { ["messages"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["role"] = "user", ["content"] = text }) };
        PiiJsonScanner.Scan(body, redact: false, filters).OnlyRecorded.ShouldBeFalse();
    }
}

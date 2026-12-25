using System.Text.Json.Nodes;
using Fors.Domain.Pii;
using Fors.Domain.Providers;
using Fors.Domain.Requests;

namespace Fors.Domain.Tests;

public class PiiDetectorTests
{
    [Theory]
    [InlineData("Mitt personnummer är 19121212-1212.")]
    [InlineData("pnr: 121212-1212")]
    [InlineData("pnr 1212121212 tack")]
    [InlineData("191212121212")]
    [InlineData("121212+1212")] // over 100 years old
    public void Detects_valid_personnummer(string text) =>
        PiiDetector.Detect(text).ShouldContain(m => m.Category == PiiCategory.Personnummer);

    // Made-up numbers (wrong check digit) are what people paste when testing, so every unambiguous shape is caught
    // without Luhn: a separator ('-', '+' or one space) or a four-digit year.
    [Theory]
    [InlineData("pnr 900101-1234")] // YYMMDD-NNNN
    [InlineData("pnr 900101+1234")]
    [InlineData("pnr 900101 1234")]
    [InlineData("pnr 19900101-1234")] // YYYYMMDD-NNNN
    [InlineData("pnr 19900101 1234")]
    [InlineData("pnr 199001011234")] // YYYYMMDDNNNN
    [InlineData("pnr 200512241234 tack")]
    [InlineData("pnr 18991231-0000")]
    [InlineData("Anna 900101 - 1234")]
    [InlineData("Anna 19900101 -1234")]
    public void Detects_personnummer_with_separator_or_century_without_luhn(string text) =>
        PiiDetector.Detect(text).ShouldContain(m => m.Category == PiiCategory.Personnummer);

    [Fact]
    public void Redacts_whole_personnummer_in_every_format()
    {
        foreach (var value in new[] { "900101-1234", "9001011239", "19900101-1234", "199001011234", "900101 1234" })
        {
            var text = $"Patienten har {value}.";
            var matches = PiiDetector.Detect(text);
            PiiDetector.Redact(text, matches).ShouldBe("Patienten har [PERSONNUMMER].", value);
        }
    }

    [Theory]
    [InlineData("9001011234")] // YYMMDDNNNN with bad check digit: too ambiguous without Luhn
    [InlineData("121312-1212")] // month 13
    [InlineData("900230-1234")] // 30 February
    [InlineData("19900132-1234")] // day 32
    [InlineData("19901301 1234")] // month 13
    [InlineData("210001011234")] // century 21
    [InlineData("1990010112345")] // 13 digits
    [InlineData("Ärende 2026-1234 gäller")]
    [InlineData("Summa 1000000 kr")]
    public void Rejects_invalid_personnummer(string text) =>
        PiiDetector.Detect(text).ShouldNotContain(m => m.Category == PiiCategory.Personnummer || m.Category == PiiCategory.Samordningsnummer);

    [Theory]
    [InlineData("Ring 0701234567")]
    [InlineData("Ring 070-1234567")]
    [InlineData("Ring 070-123 45 67")]
    [InlineData("Ring 0907123456")]
    public void Phone_numbers_are_not_personnummer(string text)
    {
        var matches = PiiDetector.Detect(text);
        matches.ShouldNotContain(m => m.Category == PiiCategory.Personnummer || m.Category == PiiCategory.Samordningsnummer);
        matches.ShouldContain(m => m.Category == PiiCategory.Phone);
    }

    [Theory]
    [InlineData("samordningsnr 900161-1234")]
    [InlineData("samordningsnr 199001611234")]
    public void Detects_samordningsnummer_without_luhn(string text) =>
        PiiDetector.Detect(text).ShouldContain(m => m.Category == PiiCategory.Samordningsnummer);

    [Fact]
    public void Bare_ten_digit_samordningsnummer_needs_luhn()
    {
        var body = "900161123";
        var check = Enumerable.Range(0, 10).First(d => PiiDetector.LuhnValid(body + d));
        PiiDetector.Detect(body + check).ShouldContain(m => m.Category == PiiCategory.Samordningsnummer);
        PiiDetector.Detect(body + ((check + 1) % 10)).ShouldBeEmpty();
    }

    [Fact]
    public void Detects_samordningsnummer()
    {
        // Day 12 + 60 = 72; compute a valid check digit to keep the test self-contained.
        var body = "121272123";
        var check = Enumerable.Range(0, 10).First(d => PiiDetector.LuhnValid(body + d));
        PiiDetector.Detect($"samordningsnr 121272-123{check}").ShouldContain(m => m.Category == PiiCategory.Samordningsnummer);
    }

    [Fact]
    public void Leap_day_is_validated()
    {
        var body = "000229123";
        var check = Enumerable.Range(0, 10).First(d => PiiDetector.LuhnValid(body + d));
        PiiDetector.Detect($"20000229-123{check}").ShouldContain(m => m.Category == PiiCategory.Personnummer);

        body = "010229123";
        check = Enumerable.Range(0, 10).First(d => PiiDetector.LuhnValid(body + d));
        PiiDetector.Detect($"20010229-123{check}").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Maila anna.andersson@umea.se idag", PiiCategory.Email)]
    [InlineData("Ring 070-123 45 67", PiiCategory.Phone)]
    [InlineData("Ring +46 70 123 45 67", PiiCategory.Phone)]
    [InlineData("Växel 090-16 10 00", PiiCategory.Phone)]
    [InlineData("IBAN SE45 5000 0000 0583 9825 7466", PiiCategory.Iban)]
    public void Detects_other_categories(string text, PiiCategory expected) =>
        PiiDetector.Detect(text).ShouldContain(m => m.Category == expected);

    [Fact]
    public void Invalid_iban_is_ignored() =>
        PiiDetector.Detect("SE45 5000 0000 0583 9825 7467").ShouldNotContain(m => m.Category == PiiCategory.Iban);

    // Right check digit (900101-1239), no label: other ways to write it than the usual ones.
    [Theory]
    [InlineData("19900101 - 1239")]
    [InlineData("900101 -1239")]
    [InlineData("900101-\n1239")] // broken over two lines
    [InlineData("19900101\t1239")] // two spreadsheet columns
    [InlineData("19900101  1239")]
    [InlineData("1990-01-01-1239")]
    [InlineData("1990-01-01 1239")]
    [InlineData("1990-01-011239")]
    [InlineData("1990 01 01 1239")]
    [InlineData("1990.01.01-1239")]
    [InlineData("1990/01/01-1239")]
    [InlineData("90-01-01-1239")]
    [InlineData("900101/1239")]
    [InlineData("19900101_1239")]
    [InlineData("900101\u22121239")] // minus sign
    public void Detects_personnummer_in_unusual_forms(string value)
    {
        var text = PiiDetector.Canonical($"Hej, {value} är det.");
        PiiDetector.Redact(text, PiiDetector.Detect(text)).ShouldBe("Hej, [PERSONNUMMER] är det.");
    }

    // The label settles it: wrong check digits, and dates that do not exist, are typing mistakes then.
    [Theory]
    [InlineData("personnummer 9001011234")]
    [InlineData("Pnr: 9001011234")]
    [InlineData("PERSONNR 900101/1234")]
    [InlineData("Barnets personnummer är 1990-01-01-1234")]
    [InlineData("personnummer: 19901301-1234")] // month 13
    [InlineData("pnr 9002301234")] // 30 February
    [InlineData("personnummer 9001011239, 9101011234")]
    [InlineData("personnummer 0701231234")] // also the shape of a mobile number
    [InlineData("personal identity number 9001011234")]
    [InlineData("{\"pnr\":\"9001011234\"}")]
    [InlineData("{\"personnummer\": 9001011234}")]
    public void A_label_makes_it_a_personnummer_whatever_the_check_digit(string text) =>
        PiiDetector.Detect(text).ShouldContain(m => m.Category == PiiCategory.Personnummer && m.Length >= 10);

    [Theory]
    [InlineData("skåpnr 9001011234")] // ends in "pnr", but is another word
    [InlineData("personnummer 900101-1234, org.nr 556677-8899")] // no such date, and not what the label is about
    [InlineData("Klart 2024-03-15\n1239 rader")] // a date and a number on the next line
    public void A_label_is_only_about_the_number_after_it(string text) =>
        PiiDetector.Detect(text).Count(m => m.Category == PiiCategory.Personnummer).ShouldBe(text.Contains("900101-", StringComparison.Ordinal) ? 1 : 0);

    [Theory]
    [InlineData("Datum 15-03-2024 och 08-04-2025")]
    [InlineData("Skapad 2024-07-31 2040")]
    [InlineData("Mätvärde 3.0123456789")]
    [InlineData("Koordinat 63.04310463, 20.08123456")]
    [InlineData("commit 9f0701234567ab03")]
    [InlineData("id 550e8400-e29b-41d4-a716-077099928330")]
    [InlineData("Artikel 018270040")]
    [InlineData("Ärendenummer 0204009762")]
    [InlineData("Fakturanummerserie 043132718305")]
    [InlineData("Bytes 01 02 03 04 05 06")]
    [InlineData("![logo](icon@2x.png)")]
    [InlineData("git clone git@github.com:org/repo.git")]
    public void Dates_measurements_and_ids_are_not_personal_data(string text) => PiiDetector.Detect(text).ShouldBeEmpty();

    [Theory]
    [InlineData("08-123 456 78")] // Stockholm
    [InlineData("08-12 34 56")]
    [InlineData("08-123 45 67")]
    [InlineData("+46 8 123 456 78")]
    [InlineData("090-16 10 00")]
    [InlineData("090/16 10 00")]
    [InlineData("0920-123 45")]
    [InlineData("0701234567")]
    [InlineData("070-123 45 67")]
    [InlineData("070 123 45 67")]
    [InlineData("+46701234567")]
    [InlineData("0046 70 123 45 67")]
    [InlineData("+46 (0)70-123 45 67")]
    public void Phone_numbers_are_redacted_whole(string value)
    {
        foreach (var (before, after) in new[] { ("Kontakt: ", "."), ("(", ")"), ("tel", ", tack"), ("5,", ",x") })
        {
            var text = before + value + after;
            PiiDetector.Redact(text, PiiDetector.Detect(text)).ShouldBe(before + "[TELEFON]" + after, text);
        }
    }

    [Fact]
    public void A_bare_landline_number_needs_a_word_that_says_so()
    {
        PiiDetector.Detect("Telefon 090161000").ShouldHaveSingleItem().Category.ShouldBe(PiiCategory.Phone);
        PiiDetector.Detect("Artikel 090161000").ShouldBeEmpty();
    }

    [Fact]
    public void Text_without_pii_returns_nothing() =>
        PiiDetector.Detect("Sammanfatta detaljplanen för Västerslätt i tre punkter.").ShouldBeEmpty();

    [Fact]
    public void Redact_replaces_values_with_placeholders()
    {
        const string text = "Hej, jag heter Anna (19121212-1212), mejl anna@umea.se.";
        var redacted = PiiDetector.Redact(text, PiiDetector.Detect(text));

        redacted.ShouldBe("Hej, jag heter Anna ([PERSONNUMMER]), mejl [E-POST].");
    }
}

public class PiiJsonScannerTests
{
    private static JsonNode ChatBody() => JsonNode.Parse("""
        {
          "model": "fors/chat-standard",
          "messages": [
            { "role": "system", "content": "Du är en hjälpsam assistent." },
            { "role": "user", "content": [
                { "type": "text", "text": "Mitt pnr är 121212-1212 och mejl anna@umea.se" },
                { "type": "image_url", "image_url": { "url": "data:image/png;base64,AAAA" } }
            ] }
          ],
          "user": "anna@umea.se"
        }
        """)!;

    [Fact]
    public void Scan_counts_categories_without_modifying_body()
    {
        var body = ChatBody();
        var original = body.ToJsonString();

        var result = PiiJsonScanner.Scan(body, redact: false);

        result.HasPii.ShouldBeTrue();
        result.Counts[PiiCategory.Personnummer].ShouldBe(1);
        result.Counts[PiiCategory.Email].ShouldBe(2); // the message's and the "user" field's: the provider receives both
        result.Summary.ShouldBe("Personnummer:1,Email:2");
        body.ToJsonString().ShouldBe(original);
    }

    [Fact]
    public void Scan_with_redact_rewrites_only_content()
    {
        var body = ChatBody();
        PiiJsonScanner.Scan(body, redact: true);

        var text = body["messages"]![1]!["content"]![0]!["text"]!.GetValue<string>();
        text.ShouldBe("Mitt pnr är [PERSONNUMMER] och mejl [E-POST]");
        body["model"]!.GetValue<string>().ShouldBe("fors/chat-standard");
        body.ToJsonString().ShouldNotContain("121212-1212");
    }

    [Fact]
    public void Scan_leaves_file_payloads_alone()
    {
        // The base64 happens to contain a valid personnummer; redacting it would corrupt the file.
        const string Payload = "data:application/pdf;base64,QUJD1212121212QUJD";
        var body = JsonNode.Parse($$$"""
            {"messages":[{"role":"user","content":[
              {"type":"file","file":{"filename":"a.pdf","file_data":"{{{Payload}}}"}},
              {"type":"video_url","video_url":"data:video/mp4;base64,QUJD1212121212QUJD"}]}],
             "input":[{"role":"user","content":[{"type":"input_file","file_data":"{{{Payload}}}"}]}]}
            """)!;

        PiiJsonScanner.Scan(body, redact: true).HasPii.ShouldBeFalse();
        body["messages"]![0]!["content"]![0]!["file"]!["file_data"]!.GetValue<string>().ShouldBe(Payload);
    }

    [Fact]
    public void A_thought_signature_is_skipped_only_when_it_can_be_one()
    {
        var signature = new string('A', 300) + "1212121212" + new string('B', 300);
        PiiJsonScanner.Scan(Conversation(signature), redact: true).HasPii.ShouldBeFalse();
        PiiJsonScanner.Text(Conversation(signature), 10_000).ShouldNotContain(signature);

        PiiJsonScanner.Scan(Conversation("191212121212"), redact: false).Counts[PiiCategory.Personnummer].ShouldBe(1);
        PiiJsonScanner.Scan(Conversation("data: 19121212-1212"), redact: false).Counts[PiiCategory.Personnummer].ShouldBe(1);
        PiiJsonScanner.Scan(Conversation(new string('A', 300) + " 19121212-1212"), redact: false).Counts[PiiCategory.Personnummer].ShouldBe(1);

        static JsonNode Conversation(string signature) => JsonNode.Parse($$$$"""
            {"messages":[{"role":"assistant","tool_calls":[{"id":"c","type":"function","function":{"name":"f","arguments":"{}"},"extra_content":{"google":{"thought_signature":"{{{{signature}}}}"}}}]}]}
            """)!;
    }

    [Fact]
    public void Images_and_videos_are_skipped_only_when_they_hold_media()
    {
        var base64 = new string('A', 300) + "1212121212" + new string('B', 300);
        var media = JsonNode.Parse($$"""
            {"images":["data:image/png;base64,QUJD191212121212","{{base64}}"],"videos":["{{base64}}"]}
            """)!;
        PiiJsonScanner.Scan(media, redact: true).HasPii.ShouldBeFalse();

        var text = JsonNode.Parse("""
            {"messages":[{"role":"user","content":"hej"}],"metadata":{"images":["personnummer 19121212-1212"],"videos":["191212121212"]}}
            """)!;
        PiiJsonScanner.Scan(text, redact: false).Counts[PiiCategory.Personnummer].ShouldBe(2);
        PiiJsonScanner.Text(text, 1000).ShouldContain("19121212-1212");
    }

    [Theory]
    [InlineData(PiiPolicy.Allow, PiiDecision.Forward)]
    [InlineData(PiiPolicy.Redact, PiiDecision.ForwardRedacted)]
    [InlineData(PiiPolicy.Block, PiiDecision.Block)]
    [InlineData(PiiPolicy.RerouteToOnPrem, PiiDecision.ForwardOnPremOnly)]
    public void Decide_maps_policy_when_pii_found(PiiPolicy policy, PiiDecision expected) =>
        PiiJsonScanner.Decide(policy, PiiJsonScanner.Scan(ChatBody(), false)).ShouldBe(expected);

    [Fact]
    public void Scan_redacts_personnummer_in_string_and_content_part_chat_messages()
    {
        var body = JsonNode.Parse("""
            {"model":"fors/chat","messages":[
              {"role":"user","content":"Mitt pnr är 900101-1234"},
              {"role":"user","content":[{"type":"text","text":"och hans är 199001011234"}]}]}
            """)!;

        var result = PiiJsonScanner.Scan(body, redact: true);

        result.Counts[PiiCategory.Personnummer].ShouldBe(2);
        body["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("Mitt pnr är [PERSONNUMMER]");
        body["messages"]![1]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("och hans är [PERSONNUMMER]");
    }

    [Fact]
    public void Scan_reads_anthropic_plain_text_and_content_documents_but_not_file_sources()
    {
        var body = JsonNode.Parse("""
            {"model":"claude","messages":[{"role":"user","content":[
              {"type":"document","source":{"type":"text","media_type":"text/plain","data":"Pnr 19900101-1234"}},
              {"type":"document","source":{"type":"content","content":[{"type":"text","text":"mejl anna@umea.se"}]}},
              {"type":"document","source":{"type":"base64","media_type":"application/pdf","data":"QUJD1212121212QUJD"}},
              {"type":"image","source":{"type":"url","url":"https://example.se/199001011234.png"}},
              {"type":"text","text":"Sammanfatta."}]}]}
            """)!;

        var result = PiiJsonScanner.Scan(body, redact: true);

        result.Summary.ShouldBe("Personnummer:1,Email:1");
        var content = body["messages"]![0]!["content"]!;
        content[0]!["source"]!["data"]!.GetValue<string>().ShouldBe("Pnr [PERSONNUMMER]");
        content[1]!["source"]!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("mejl [E-POST]");
        content[2]!["source"]!["data"]!.GetValue<string>().ShouldBe("QUJD1212121212QUJD");
    }

    [Fact]
    public void Scan_reads_message_names_but_not_tool_names()
    {
        var body = JsonNode.Parse("""
            {"model":"m","messages":[{"role":"user","name":"19900101-1234","content":"hej"}],
             "tools":[{"type":"function","function":{"name":"lookup_199001011234","parameters":{}}}]}
            """)!;

        var result = PiiJsonScanner.Scan(body, redact: true);

        result.Counts[PiiCategory.Personnummer].ShouldBe(1);
        body["messages"]![0]!["name"]!.GetValue<string>().ShouldBe("[PERSONNUMMER]");
        body["tools"]![0]!["function"]!["name"]!.GetValue<string>().ShouldBe("lookup_199001011234");
    }

    [Theory]
    [InlineData("""{"id":"19900101-1234"}""", "19900101-1234")]
    [InlineData("""{"name":"19900101-1234","type":"19900101-1234"}""", "19900101-1234")]
    [InlineData("""{"data":"data: 19900101-1234"}""", "19900101-1234")]
    [InlineData("""{"pnr":199001011234}""", "199001011234")] // a number
    [InlineData("""{"person":{"nr":[9001011239]}}""", "9001011239")]
    [InlineData("""{"personal_identity_number":"9001011234"}""", "9001011234")] // wrong check digit; the field's name says what it is
    [InlineData("""{"personnummer":9001011234}""", "9001011234")]
    [InlineData("""{"19900101-1234":{"status":"ok"}}""", "19900101-1234")] // the field's name itself
    public void Scan_reads_everything_in_a_tool_calls_input_and_metadata(string data, string value)
    {
        foreach (var request in new[]
        {
            """{"messages":[{"role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"lookup","input":DATA}]}]}""",
            """{"messages":[],"metadata":DATA}""",
        })
        {
            var body = JsonNode.Parse(request.Replace("DATA", data, StringComparison.Ordinal))!;

            PiiJsonScanner.Scan(body, redact: false).Counts[PiiCategory.Personnummer].ShouldBeGreaterThan(0);
            PiiJsonScanner.Scan(body, redact: true).HasPii.ShouldBeTrue();

            body.ToJsonString().ShouldNotContain(value);
            body.ToJsonString().ShouldContain("[PERSONNUMMER]");
            PiiJsonScanner.Scan(body, redact: false).HasPii.ShouldBeFalse();
        }
    }

    [Fact]
    public void Scan_leaves_files_amounts_and_the_requests_own_numbers_alone()
    {
        var file = new string('A', 300) + "1212121212" + new string('B', 300);
        var body = JsonNode.Parse($$$"""
            {"seed":199001011234,"messages":[{"role":"assistant","content":[{"type":"tool_use","id":"19900101-1234","name":"f",
              "input":{"file":"{{{file}}}","small":"data:image/png;base64,QUJD191212121212","amount":1250,"unix":1731234567,"phone":701234567}}]}]}
            """)!;
        var before = body.ToJsonString();

        PiiJsonScanner.Scan(body, redact: true).HasPii.ShouldBeFalse();
        body.ToJsonString().ShouldBe(before);
    }

    [Fact]
    public void Redacted_field_names_stay_unique()
    {
        var body = JsonNode.Parse("""{"metadata":{"19900101-1234":"a","19910101-1234":"b"}}""")!;

        PiiJsonScanner.Scan(body, redact: true).Counts[PiiCategory.Personnummer].ShouldBe(2);

        body.ToJsonString().ShouldBe("""{"metadata":{"[PERSONNUMMER]":"a","[PERSONNUMMER] 2":"b"}}""");
    }

    [Theory]
    [InlineData("Pnr \uFF11\uFF19\uFF19\uFF10\uFF10\uFF11\uFF10\uFF11-\uFF11\uFF12\uFF13\uFF14")] // full-width digits
    [InlineData("Pnr 19900101\u00A01234")] // no-break space (pasted from Word or Outlook)
    [InlineData("Pnr 1990\u200B0101-1234")] // zero-width space
    [InlineData("Pnr 19900101\u20111234")] // non-breaking hyphen
    [InlineData("Pnr 199001\u00AD01\u20601234")] // soft hyphen and word joiner
    [InlineData("Pnr \u0661\u0669\u0669\u0660\u0660\u0661\u0660\u0661-\u0661\u0662\u0663\u0664")] // Arabic-Indic digits
    public void Scan_catches_look_alike_characters(string text)
    {
        var body = JsonNode.Parse($$"""{"model":"m","messages":[{"role":"user","content":{{System.Text.Json.JsonSerializer.Serialize(text)}}}]}""")!;

        var result = PiiJsonScanner.Scan(body, redact: true);

        result.Counts.GetValueOrDefault(PiiCategory.Personnummer).ShouldBe(1, text);
        body["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("Pnr [PERSONNUMMER]");
    }

    [Theory]
    [InlineData("Hej, jag heter Åsa och bor i Umeå.")]
    [InlineData("Plain ASCII text with a - hyphen.")]
    [InlineData("Ärende \u2013 med tankstreck")]
    public void Canonical_keeps_ordinary_text(string text)
    {
        var canonical = PiiDetector.Canonical(text);
        if (!text.Contains('–', StringComparison.Ordinal))
        {
            ReferenceEquals(canonical, text).ShouldBeTrue(); // no copy for ordinary prose
        }

        canonical.Replace('-', '–').ShouldBe(text.Replace('-', '–'));
    }

    [Fact]
    public void Decide_forwards_when_no_pii() =>
        PiiJsonScanner.Decide(PiiPolicy.Block, PiiJsonScanner.Scan(JsonNode.Parse("""{"input":"hej"}"""), false)).ShouldBe(PiiDecision.Forward);
}

public class RequestRewriterTests
{
    [Fact]
    public void Standard_profile_only_sets_model_and_preserves_unknown_fields()
    {
        var body = JsonNode.Parse("""{"model":"fors/chat","max_tokens":100,"temperature":0.2,"future_param":{"x":1},"verbosity":"low"}""")!.AsObject();

        RequestRewriter.Apply(body, GatewayEndpoint.ChatCompletions, "gpt-4o-mini", ParameterProfile.Standard, streaming: false);

        body["model"]!.GetValue<string>().ShouldBe("gpt-4o-mini");
        body["max_tokens"]!.GetValue<int>().ShouldBe(100);
        body["temperature"]!.GetValue<double>().ShouldBe(0.2);
        body["future_param"]!["x"]!.GetValue<int>().ShouldBe(1);
        body["verbosity"]!.GetValue<string>().ShouldBe("low");
        body["stream_options"].ShouldBeNull();
    }

    [Fact]
    public void Reasoning_profile_rewrites_for_gpt5_and_gpt6_families()
    {
        var body = JsonNode.Parse("""{"model":"fors/smart","max_tokens":500,"temperature":0.7,"top_p":0.9,"reasoning_effort":"high"}""")!.AsObject();

        RequestRewriter.Apply(body, GatewayEndpoint.ChatCompletions, "gpt-6", ParameterProfile.OpenAIReasoning, streaming: false);

        body["max_tokens"].ShouldBeNull();
        body["max_completion_tokens"]!.GetValue<int>().ShouldBe(500);
        body["temperature"].ShouldBeNull();
        body["top_p"].ShouldBeNull();
        body["reasoning_effort"]!.GetValue<string>().ShouldBe("high");
    }

    /// <summary>Client libraries write out parameters that nobody set: leaving those out changes nothing.</summary>
    [Fact]
    public void Reasoning_profile_tells_what_it_left_out()
    {
        var ignored = new SortedSet<string>(StringComparer.Ordinal);
        var body = JsonNode.Parse("""{"model":"x","max_tokens":5,"temperature":0.2,"top_p":1,"presence_penalty":0,"frequency_penalty":0.5,"logprobs":false,"top_logprobs":null,"logit_bias":{}}""")!.AsObject();
        RequestRewriter.Apply(body, GatewayEndpoint.ChatCompletions, "gpt-6", ParameterProfile.OpenAIReasoning, streaming: false, ignored);
        body.ToJsonString().ShouldBe("""{"model":"gpt-6","max_completion_tokens":5}""");
        ignored.ShouldBe(["frequency_penalty", "temperature"]);
    }

    [Fact]
    public void Streaming_requests_ask_for_usage()
    {
        var body = JsonNode.Parse("""{"model":"x","stream":true,"stream_options":{"foo":true}}""")!.AsObject();
        RequestRewriter.Apply(body, GatewayEndpoint.ChatCompletions, "m", ParameterProfile.Standard, streaming: true);

        body["stream_options"]!["include_usage"]!.GetValue<bool>().ShouldBeTrue();
        body["stream_options"]!["foo"]!.GetValue<bool>().ShouldBeTrue();
    }

    /// <summary>The next candidate must start from what the client sent, whatever the last one's rewrite did.</summary>
    [Theory]
    [InlineData(ParameterProfile.Standard, false, false)]
    [InlineData(ParameterProfile.Standard, true, true)]
    [InlineData(ParameterProfile.OpenAIReasoning, true, false)]
    [InlineData(ParameterProfile.OpenAIReasoning, false, true)]
    public void Saved_fields_undo_the_rewrite(ParameterProfile profile, bool streaming, bool everyField)
    {
        var json = everyField
            ? """
              {"model":"fors/chat","messages":[{"role":"user","content":"Hej å"}],"max_tokens":100,"temperature":0.2,"top_p":null,"presence_penalty":1,
               "frequency_penalty":1,"logprobs":true,"top_logprobs":2,"logit_bias":{"50256":-100},"stream_options":{"foo":true},"quality":"low","future":{"x":1}}
              """
            : """{"model":"fors/chat","messages":[]}""";
        var body = JsonNode.Parse(json)!.AsObject();

        // Two candidates in a row, as when the first two of three fail.
        for (var i = 0; i < 2; i++)
        {
            var saved = RequestRewriter.Save(body);
            RequestRewriter.Apply(body, GatewayEndpoint.ChatCompletions, "gpt-6", profile, streaming);
            body[GdmDocumentQuality.Field] = GdmDocumentQuality.Advanced;
            JsonNode.DeepEquals(body, JsonNode.Parse(json)).ShouldBeFalse();
            saved.Restore(body);
            JsonNode.DeepEquals(body, JsonNode.Parse(json)).ShouldBeTrue(body.ToJsonString());
        }
    }

    [Fact]
    public void Reads_requested_max_output_tokens_and_stream_flag()
    {
        var body = JsonNode.Parse("""{"max_output_tokens":2048,"stream":true}""")!.AsObject();
        RequestRewriter.RequestedMaxOutputTokens(body).ShouldBe(2048);
        RequestRewriter.IsStreaming(body).ShouldBeTrue();
        RequestRewriter.RequestedMaxOutputTokens(new JsonObject()).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{}""", 1)]
    [InlineData("""{"n":3}""", 3)]
    [InlineData("""{"n":"4"}""", 4)] // multipart forms carry every value as a string
    [InlineData("""{"n":0}""", 1)]
    [InlineData("""{"n":-2}""", 1)]
    [InlineData("""{"n":"-2"}""", 1)]
    [InlineData("""{"n":"x"}""", 1)]
    [InlineData("""{"n":null}""", 1)]
    [InlineData("""{"n":1000000}""", RequestRewriter.MaxEstimatedImages)]
    public void Reads_the_requested_image_count(string json, int expected) =>
        RequestRewriter.RequestedImageCount(JsonNode.Parse(json)!.AsObject()).ShouldBe(expected);
}

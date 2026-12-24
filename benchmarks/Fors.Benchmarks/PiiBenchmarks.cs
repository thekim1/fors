using System.Globalization;
using System.Text;
using BenchmarkDotNet.Attributes;
using Fors.Domain.Pii;

namespace Fors.Benchmarks;

/// <summary>
/// The personal data detector on text with numbers in it, which is what costs: text without a digit or '@' is skipped by a
/// vectorised scan. None of it is personal data, so this is what every message of a key with a PII policy pays.
/// </summary>
[MemoryDiagnoser]
public class PiiBenchmarks
{
    private string _text = null!;
    private PiiFilterSet _filters = null!;

    /// <summary>message: 0.5 KB; document: 64 KB of prose with sections, dates and amounts; log: 64 KB of timestamps, ids and numbers.</summary>
    [Params("message", "document", "log")]
    public string Text { get; set; } = "message";

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(1);
        var length = Text == "message" ? 512 : 64 * 1024;
        var text = new StringBuilder(length + 200);
        while (text.Length < length)
        {
            if (Text == "log")
            {
                text.Append(CultureInfo.InvariantCulture, $"{new DateTime(2026, 1, 1).AddMinutes(random.Next(500_000)):yyyy-MM-dd HH:mm:ss};{random.Next(100_000)};{random.Next(1000)},{random.Next(10, 100)};{random.Next():x8}\n");
            }
            else
            {
                text.Append("Enligt § 4 gäller 2 våningar och 350 m² på fastigheten, beslut 2024-03-15. Beskriv vad som gäller för byggnadens höjd och läge i kvarteret. ");
            }
        }

        _text = text.ToString(0, length);
        _filters = PiiFilterSet.Create([.. Enumerable.Range(1, 10).Select(i => new PiiFilter($"Filter {i}", $@"\bREF{i}-\d{{4,8}}\b", $"REF{i}", PiiFilterMode.Detect))], []);
        _ = PiiDetector.Detect(_text, filters: _filters);
    }

    [Benchmark(Description = "Detect")]
    public int Detect() => PiiDetector.Detect(PiiDetector.Canonical(_text)).Count;

    [Benchmark(Description = "Detect, ten filters of the administrators' own")]
    public int DetectWithFilters() => PiiDetector.Detect(PiiDetector.Canonical(_text), filters: _filters).Count;
}

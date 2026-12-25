using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Tests;

/// <summary>
/// Translations checked against the files in <c>Golden/{name}</c>: one case per file, with what goes in and what must come out. After a
/// deliberate change, or for a new case with only the input, run the tests with <c>UPDATE_GOLDEN=1</c> and review the difference.
/// </summary>
internal sealed class GoldenFiles(string name)
{
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public TheoryData<string> Cases(string kind) => [.. Directory.EnumerateFiles(Folder(kind)).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    /// <summary>A JSON file: <paramref name="translate"/> gets it, and what it returns must be in the file's <paramref name="output"/>.</summary>
    public async Task CheckAsync(string kind, string file, string output, Func<JsonObject, JsonNode> translate)
    {
        var path = Path.Combine(Folder(kind), file);
        var golden = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        var expected = golden.ToJsonString(Readable) + "\n";
        golden[output] = translate(golden);
        await CheckAsync(path, expected, golden.ToJsonString(Readable) + "\n");
    }

    /// <summary>A text file with the events a provider sends, a divider, and the chunks the client gets.</summary>
    public async Task CheckStreamAsync(string file, Func<string, IAsyncEnumerable<SseEvent>> read, Func<SseEvent, IEnumerable<SseEvent>> translate)
    {
        const string divider = "=== Chat Completions";
        var path = Path.Combine(Folder("streams"), file);
        var golden = (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        var provider = golden.Split(divider)[0];
        var client = new StringBuilder();
        await foreach (var evt in read(provider))
        {
            foreach (var chunk in translate(evt))
            {
                client.Append("data: ").Append(chunk.Data).Append("\n\n");
            }
        }

        await CheckAsync(path, golden, $"{provider}{divider}\n\n{client.ToString().TrimEnd()}\n");
    }

    public static IAsyncEnumerable<SseEvent> ServerSentEvents(string text) =>
        SseReader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), TestContext.Current.CancellationToken);

    private static async Task CheckAsync(string path, string expected, string actual)
    {
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, actual, TestContext.Current.CancellationToken);
            return;
        }

        actual.ShouldBe(expected);
    }

    private string Folder(string kind, [CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "Golden", name, kind);
}

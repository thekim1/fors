// What Fors itself finds in the texts of a JSON file, one line each: the text in its one form (UTF-16, base64) and the matches. Run by pii.mjs.
#:project ../../../../src/Fors.Domain/Fors.Domain.csproj
#:property PublishAot=false
using System.Text;
using System.Text.Json;
using Fors.Domain.Pii;

using var texts = JsonDocument.Parse(File.ReadAllBytes(args[0]));
using var output = new StreamWriter(args[1]);
foreach (var item in texts.RootElement.EnumerateArray())
{
    var text = PiiDetector.Canonical(item.GetString()!);
    var found = PiiDetector.Detect(text).Select(m => $"{m.Start},{m.Start + m.Length},{PiiDetector.Placeholder(m.Category!.Value)}");
    output.WriteLine($"{Convert.ToBase64String(Encoding.Unicode.GetBytes(text))} {string.Join(';', found)}");
}

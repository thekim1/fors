using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Fors.AdminApi.Tests.ApiTypes;

/// <summary>The admin UI's types are generated from the API, so a changed record that is not regenerated fails here.</summary>
public class ApiTypesTests(AdminFixture fixture)
{
    [Fact]
    public async Task The_admin_ui_has_the_types_the_api_describes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = await fixture.ClientAsync();
        var types = TypeScriptTypes.Write(JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!);
        var path = GeneratedFile();
        if (Environment.GetEnvironmentVariable("UPDATE_API_TYPES") == "1")
        {
            await File.WriteAllTextAsync(path, types, ct);
        }

        (await File.ReadAllTextAsync(path, ct)).ReplaceLineEndings("\n")
            .ShouldBe(types, "src/admin-ui/src/api/generated.ts is out of date: run scripts/Update-ApiTypes.ps1 and commit the file.");
    }

    private static string GeneratedFile([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "..", "src", "admin-ui", "src", "api", "generated.ts"));
}

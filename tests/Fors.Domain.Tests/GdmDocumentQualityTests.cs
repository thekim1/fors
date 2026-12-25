using System.Text.Json.Nodes;
using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

/// <summary>GDM charges advanced document conversion as another model, so what is sent must be what the deployment is billed as.</summary>
public sealed class GdmDocumentQualityTests
{
    [Theory]
    [InlineData("\"advanced\"", true)]
    [InlineData("\" ADVANCED \"", true)]
    [InlineData("[\"standard\",\"advanced\"]", true)] // a form with the field twice
    [InlineData("[\"advanced\"]", true)] // a policy may hold any JSON
    [InlineData("\"standard\"", false)]
    [InlineData("[\"standard\"]", false)]
    [InlineData("[]", false)]
    [InlineData("[null,1]", false)]
    [InlineData("{\"advanced\":true}", false)]
    [InlineData("1", false)]
    [InlineData("null", false)]
    public void Reads_what_the_request_asks_for(string quality, bool advanced)
    {
        var fields = Fields(quality);

        GdmDocumentQuality.RequestsAdvanced(fields).ShouldBe(advanced);
        GdmDocumentQuality.BillsAdvancedAsStandard(Deployment(ProviderType.Gdm, "docling"), fields).ShouldBe(advanced);
        GdmDocumentQuality.BillsAdvancedAsStandard(Deployment(ProviderType.Gdm, "docling-advanced"), fields).ShouldBeFalse();
        GdmDocumentQuality.BillsAdvancedAsStandard(Deployment(ProviderType.OpenAICompatible, "docling"), fields).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ProviderType.Gdm, "docling", "\"advanced\"", null, true)]
    [InlineData(ProviderType.Gdm, "docling", "[\"standard\",\"advanced\"]", null, true)]
    [InlineData(ProviderType.Gdm, "docling", "\"standard\"", "\"standard\"", false)]
    [InlineData(ProviderType.Gdm, "docling", null, null, false)]
    [InlineData(ProviderType.Gdm, "docling-advanced", "\"standard\"", "\"advanced\"", false)]
    [InlineData(ProviderType.Gdm, "docling-advanced", "[\"standard\",\"advanced\"]", "\"advanced\"", false)]
    [InlineData(ProviderType.Gdm, "docling-advanced", null, "\"advanced\"", false)]
    [InlineData(ProviderType.OpenAICompatible, "docling", "\"advanced\"", "\"advanced\"", false)] // a server of one's own has its own price for it
    public void Sends_what_the_deployment_is_billed_as(ProviderType provider, string model, string? quality, string? sent, bool leftOut)
    {
        var fields = Fields(quality);
        var ignored = new HashSet<string>();

        GdmDocumentQuality.Match(fields, Deployment(provider, model), ignored);

        fields["quality"]?.ToJsonString().ShouldBe(sent);
        fields.ContainsKey("quality").ShouldBe(sent is not null);
        fields["do_ocr"]!.GetValue<string>().ShouldBe("true");
        ignored.ShouldBe(leftOut ? ["quality"] : []);
    }

    private static JsonObject Fields(string? quality)
    {
        var fields = new JsonObject { ["model"] = "docling", ["do_ocr"] = "true" };
        if (quality is not null)
        {
            fields["quality"] = JsonNode.Parse(quality);
        }

        return fields;
    }

    private static ModelDeployment Deployment(ProviderType provider, string model) => new()
    {
        Name = "p/" + model, UpstreamModel = "docling", BaseModel = model, Kind = ModelKind.DocumentConversion,
        ProviderAccount = new ProviderAccount { Name = "p", Type = provider, BaseUrl = "https://p.example/v1" },
    };
}

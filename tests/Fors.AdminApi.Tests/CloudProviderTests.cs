using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers.Google;
using Fors.Infrastructure.Security;
using Fors.TestKit;

namespace Fors.AdminApi.Tests;

/// <summary>Saving providers of Amazon Bedrock, Vertex AI and the Gemini API: their credentials, addresses and data residency.</summary>
public sealed class CloudProviderTests(AdminFixture fixture)
{
    private const string AccessKey = "AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private const string Stockholm = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string Virginia = "https://bedrock-runtime.us-east-1.amazonaws.com";
    private const string VertexEu = "https://aiplatform.eu.rep.googleapis.com/v1/projects/my-project/locations/eu";
    private const string VertexGlobal = "https://aiplatform.googleapis.com/v1/projects/my-project/locations/global";
    private const string Gemini = "https://generativelanguage.googleapis.com/v1beta/openai";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Unique() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>What the form sends; <paramref name="credential"/> null leaves it out.</summary>
    private static JsonObject Provider(string type, string baseUrl, string authMode, string? credential, string residency, string? name = null, int? version = null)
    {
        var body = new JsonObject
        {
            ["name"] = name ?? "cloud-" + Unique(), ["baseUrl"] = baseUrl, ["type"] = type, ["authMode"] = authMode, ["residency"] = residency,
            ["timeoutSeconds"] = 60, ["isEnabled"] = true,
        };
        if (credential is not null) { body["credential"] = credential; }
        if (version is not null) { body["version"] = version; }
        return body;
    }

    private static async Task<JsonNode> CreateAsync(HttpClient client, JsonObject body, HttpStatusCode status = HttpStatusCode.Created)
    {
        using var response = await client.PostAsJsonAsync("/api/providers", body, Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    private static async Task<JsonNode> UpdateAsync(HttpClient client, JsonNode provider, JsonObject body, HttpStatusCode status = HttpStatusCode.OK)
    {
        body["name"] = provider["name"]!.GetValue<string>();
        body["version"] = provider["version"]!.GetValue<int>();
        using var response = await client.PutAsJsonAsync($"/api/providers/{provider["id"]}", body, Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    private static async Task<JsonNode> AddModelAsync(HttpClient client, JsonNode provider, string upstream, string? residency = null, HttpStatusCode status = HttpStatusCode.Created)
    {
        using var response = await client.PostAsJsonAsync("/api/models", new
        {
            providerId = provider["id"]!.GetValue<Guid>(), name = "m-" + Unique(), upstreamModel = upstream, kind = "Chat", parameterProfile = "Standard", isEnabled = true, residency,
        }, Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    private static string Error(JsonNode problem, string field) => problem["errors"]![field]![0]!.GetValue<string>();

    private async Task<string?> StoredCredentialAsync(JsonNode provider)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var id = provider["id"]!.GetValue<Guid>();
        var stored = await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().ProviderAccounts.AsNoTracking().Where(p => p.Id == id).Select(p => p.EncryptedCredential).SingleAsync(Ct);
        stored?.Length.ShouldBeLessThanOrEqualTo(ProviderAccount.MaxEncryptedCredentialLength);
        return scope.ServiceProvider.GetRequiredService<CredentialProtector>().Unprotect(stored);
    }

    // ---- credentials -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_three_providers_are_saved_and_never_return_their_credential()
    {
        using var client = await fixture.ClientAsync();
        var bedrock = await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "AwsAccessKey", $" {AccessKey}\n", "Eu"));
        bedrock["capabilities"]!.AsArray().Select(c => c!.GetValue<string>()).ShouldBe(["ChatCompletions", "Embeddings", "Responses", "AnthropicMessages", "Streaming"], ignoreOrder: true);
        (bedrock["priceList"]!.GetValue<string>(), bedrock["hasCredential"]!.GetValue<bool>()).ShouldBe(("amazon-bedrock", true));
        bedrock.ToJsonString().ShouldNotContain("wJalrXUtnFEMI");
        (await StoredCredentialAsync(bedrock)).ShouldBe(AccessKey);

        var gemini = await CreateAsync(client, Provider("Gemini", Gemini, "Bearer", "google-key", "External"));
        gemini["priceList"]!.GetValue<string>().ShouldBe("google");
        (await StoredCredentialAsync(gemini)).ShouldBe("google-key");

        // Of Google's file only the fields that are used are kept, so nothing can follow the addresses in it.
        var file = TestGoogleKey.Create();
        var vertex = await CreateAsync(client, Provider("VertexAI", VertexEu, "GoogleServiceAccount", file, "Eu"));
        vertex["priceList"]!.GetValue<string>().ShouldBe("google-vertex");
        vertex.ToJsonString().ShouldNotContain("PRIVATE KEY");
        var stored = JsonNode.Parse((await StoredCredentialAsync(vertex))!)!.AsObject();
        stored.Select(p => p.Key).ShouldBe(["type", "project_id", "private_key_id", "private_key", "client_email"]);
        stored["private_key"]!.GetValue<string>().ShouldBe(JsonNode.Parse(file)!["private_key"]!.GetValue<string>());
        GoogleServiceAccountKey.TryParse(stored.ToJsonString(), out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("AmazonBedrock", Stockholm, "AwsAccessKey", "a-bedrock-api-key", "ACCESS_KEY_ID:SECRET_ACCESS_KEY")]
    [InlineData("VertexAI", VertexEu, "GoogleServiceAccount", "AIzaSyExampleKey", "service_account")]
    [InlineData("VertexAI", VertexEu, "GoogleServiceAccount", """{"type":"authorized_user","client_id":"x","refresh_token":"y"}""", "service_account")]
    public async Task A_credential_of_the_wrong_kind_is_refused_without_quoting_it(string type, string baseUrl, string authMode, string credential, string mentions)
    {
        using var client = await fixture.ClientAsync();
        var problem = await CreateAsync(client, Provider(type, baseUrl, authMode, credential, "External"), HttpStatusCode.BadRequest);
        Error(problem, "credential").ShouldContain(mentions);
        problem.ToJsonString().ShouldNotContain(credential.Length > 20 ? "refresh_token" : credential);
    }

    [Fact]
    public async Task A_credential_too_long_for_the_database_is_a_field_error()
    {
        using var client = await fixture.ClientAsync();
        var session = $"{AccessKey}:{new string('t', 4000)}";
        Error(await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "AwsAccessKey", session, "Eu"), HttpStatusCode.BadRequest), "credential").ShouldBe("The credential is too long to be stored.");
        await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "AwsAccessKey", $"{AccessKey}:{new string('t', 1200)}", "Eu"));
    }

    [Fact]
    public async Task A_stored_credential_is_not_kept_for_another_kind_of_authentication()
    {
        using var client = await fixture.ClientAsync();
        var bedrock = await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "Bearer", "bedrock-key", "Eu"));

        var problem = await UpdateAsync(client, bedrock, Provider("AmazonBedrock", Stockholm, "AwsAccessKey", null, "Eu"), HttpStatusCode.BadRequest);
        Error(problem, "credential").ShouldContain("another kind");
        bedrock = await UpdateAsync(client, bedrock, Provider("AmazonBedrock", Stockholm, "AwsAccessKey", AccessKey, "Eu"));
        Error(await UpdateAsync(client, bedrock, Provider("AmazonBedrock", Stockholm, "Bearer", null, "Eu"), HttpStatusCode.BadRequest), "credential").ShouldContain("another kind");

        // Anything else can be changed without it.
        var changed = Provider("AmazonBedrock", Stockholm, "AwsAccessKey", null, "External");
        (await UpdateAsync(client, bedrock, changed))["hasCredential"]!.GetValue<bool>().ShouldBeTrue();
        (await StoredCredentialAsync(bedrock)).ShouldBe(AccessKey);
    }

    // ---- what fits together ------------------------------------------------------------------------------

    [Theory]
    [InlineData("AmazonBedrock", Stockholm, "None", "authMode", "AWS access key")]
    [InlineData("AmazonBedrock", Stockholm, "GoogleServiceAccount", "authMode", "AWS access key")]
    [InlineData("VertexAI", VertexEu, "Bearer", "authMode", "service account")]
    [InlineData("Gemini", Gemini, "XApiKeyHeader", "authMode", "API key")]
    [InlineData("OpenAICompatible", "https://api.example.se/v1", "AwsAccessKey", "authMode", "Only Amazon Bedrock")]
    [InlineData("AmazonBedrock", "https://bedrock-mantle.eu-north-1.api.aws/v1", "Bearer", "baseUrl", "OpenAI-compatible")]
    [InlineData("AmazonBedrock", "https://proxy.example.se", "AwsAccessKey", "baseUrl", "one AWS region")]
    [InlineData("VertexAI", "https://aiplatform.googleapis.com/v1/projects/my-project/locations/eu", "GoogleServiceAccount", "baseUrl", VertexEu)]
    public async Task What_does_not_fit_together_is_refused_at_the_field(string type, string baseUrl, string authMode, string field, string mentions)
    {
        using var client = await fixture.ClientAsync();
        Error(await CreateAsync(client, Provider(type, baseUrl, authMode, "secret", "External"), HttpStatusCode.BadRequest), field).ShouldContain(mentions);
    }

    [Fact]
    public async Task Only_a_provider_can_be_signed_for_not_a_Foundry_reranker()
    {
        using var client = await fixture.ClientAsync();
        var foundry = await CreateAsync(client, Provider("AzureAIFoundry", $"https://{Unique()}.services.ai.azure.com/openai/v1", "ApiKeyHeader", "key", "Eu"));
        using var response = await client.PostAsJsonAsync("/api/models", new
        {
            providerId = foundry["id"]!.GetValue<Guid>(), name = "m-" + Unique(), upstreamModel = "rerank", kind = "Rerank", parameterProfile = "Standard", isEnabled = true, publisher = "Cohere", requestAuthMode = "AwsAccessKey",
        }, Ct);
        Error(await AdminFixture.ReadAsync(response, HttpStatusCode.BadRequest), "requestAuthMode").ShouldContain("Foundry");
    }

    // ---- data residency ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("AmazonBedrock", Virginia, "Bearer", "Eu", "us-east-1")]
    [InlineData("AmazonBedrock", Stockholm, "Bearer", "OnPrem", "Amazon")]
    [InlineData("VertexAI", VertexGlobal, "GoogleServiceAccount", "Eu", "global")]
    [InlineData("Gemini", Gemini, "Bearer", "Eu", "any country")]
    [InlineData("Gemini", Gemini, "Bearer", "OnPrem", "Google")]
    public async Task A_provider_cannot_claim_a_residency_its_address_contradicts(string type, string baseUrl, string authMode, string residency, string mentions)
    {
        using var client = await fixture.ClientAsync();
        Error(await CreateAsync(client, Provider(type, baseUrl, authMode, null, residency), HttpStatusCode.BadRequest), "residency").ShouldContain(mentions);
        await CreateAsync(client, Provider(type, baseUrl, authMode, null, "External"));
    }

    [Fact]
    public async Task A_model_cannot_either_by_itself_or_through_its_provider()
    {
        using var client = await fixture.ClientAsync();
        var bedrock = await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "Bearer", null, "Eu"));
        await AddModelAsync(client, bedrock, "eu.anthropic.claude-opus-5-5");
        Error(await AddModelAsync(client, bedrock, "global.anthropic.claude-opus-5-5", status: HttpStatusCode.BadRequest), "residency").ShouldContain("global.anthropic.claude-opus-5-5");
        await AddModelAsync(client, bedrock, "global.anthropic.claude-opus-5-5", "External");

        // A provider outside the EU can have the same model without saying so, until the provider is said to be inside it.
        var external = await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "Bearer", null, "External"));
        await AddModelAsync(client, external, "global.anthropic.claude-opus-5-5");
        Error(await AddModelAsync(client, external, "us.anthropic.claude-opus-5-5", "Eu", HttpStatusCode.BadRequest), "residency").ShouldContain("us.anthropic.claude-opus-5-5");
        Error(await UpdateAsync(client, external, Provider("AmazonBedrock", Stockholm, "Bearer", null, "Eu"), HttpStatusCode.BadRequest), "residency").ShouldContain("global.anthropic.claude-opus-5-5");
    }

    [Fact]
    public async Task An_import_is_judged_as_a_whole()
    {
        using var client = await fixture.ClientAsync();
        var provider = await CreateAsync(client, Provider("AmazonBedrock", Stockholm, "Bearer", null, "External"));
        var name = provider["name"]!.GetValue<string>();
        var model = await AddModelAsync(client, provider, "global.anthropic.claude-opus-5-5");

        // The provider becomes Eu: the saved model inherits that and cannot, unless the document gives it a residency of its own.
        Error(await ImportAsync(null, HttpStatusCode.BadRequest), "residency").ShouldContain("global.anthropic.claude-opus-5-5");
        await ImportAsync("External", HttpStatusCode.OK);

        async Task<JsonNode> ImportAsync(string? residency, HttpStatusCode status)
        {
            var configuration = Provider("AmazonBedrock", Stockholm, "Bearer", null, "Eu", name);
            using var response = await client.PostAsJsonAsync("/api/ops/config/import", new
            {
                version = 1,
                providers = new[] { new { configuration } },
                models = residency is null ? [] : new[]
                {
                    new { providerName = name, prices = Array.Empty<object>(), configuration = new { providerId = Guid.Empty, name = model["name"]!.GetValue<string>(), upstreamModel = "global.anthropic.claude-opus-5-5", kind = "Chat", parameterProfile = "Standard", isEnabled = true, residency } },
                },
                routes = Array.Empty<object>(),
            }, Ct);
            return await AdminFixture.ReadAsync(response, status);
        }
    }

    // ---- the model lists -----------------------------------------------------------------------------------

    /// <summary>A region of the test's own, so that its list is too; letters only, as in AWS's names.</summary>
    private static string Region() => "eu-" + new string([.. Unique().Select(c => (char)('a' + (c % 26)))]) + "-1";

    private static async Task<JsonNode> DiscoverAsync(HttpClient client, JsonNode provider, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await client.PostAsync($"/api/providers/{provider["id"]}/discover-models", JsonContent.Create(new { }), Ct);
        return await AdminFixture.ReadAsync(response, status);
    }

    [Fact]
    public async Task A_Bedrock_model_that_is_gone_is_flagged_but_never_one_called_by_its_ARN()
    {
        using var client = await fixture.ClientAsync();
        var region = Region();
        var provider = await CreateAsync(client, Provider("AmazonBedrock", $"https://bedrock-runtime.{region}.amazonaws.com", "Bearer", "key", "External"));
        var kept = await AddModelAsync(client, provider, "amazon.nova-pro-v1:0");
        var gone = await AddModelAsync(client, provider, "amazon.titan-text-express-v1");
        var arn = await AddModelAsync(client, provider, $"arn:aws:bedrock:{region}:123456789012:provisioned-model/abc123");
        AdminFixture.ProviderLists[$"bedrock.{region}.amazonaws.com"] = (HttpStatusCode.OK, """
            {"modelSummaries":[{"modelId":"amazon.nova-pro-v1:0","modelName":"Nova Pro","inputModalities":["TEXT"],"outputModalities":["TEXT"],"inferenceTypesSupported":["ON_DEMAND"],
              "modelLifecycle":{"status":"LEGACY","endOfLifeTime":"2027-03-31T00:00:00Z"}}],"inferenceProfileSummaries":[]}
            """);

        var result = await DiscoverAsync(client, provider);

        result["models"]!.AsArray().Select(m => (m!["id"]!.GetValue<string>(), m["alreadyAdded"]!.GetValue<bool>())).ShouldBe([("amazon.nova-pro-v1:0", true)]);
        result["unlisted"]!.AsArray().Select(m => m!["id"]!.GetValue<Guid>()).ShouldBe([gone["id"]!.GetValue<Guid>()]);
        using var response = await client.GetAsync("/api/models", Ct);
        var models = (await AdminFixture.ReadAsync(response)).AsArray().ToDictionary(m => m!["id"]!.GetValue<Guid>(), m => m!);
        models[kept["id"]!.GetValue<Guid>()]["retiresOn"]!.GetValue<string>().ShouldBe("2027-03-31");
        models[arn["id"]!.GetValue<Guid>()]["unlistedSince"].ShouldBeNull();
    }

    [Fact]
    public async Task What_Vertex_AI_lists_says_nothing_about_the_saved_models()
    {
        using var client = await fixture.ClientAsync();
        var location = Region();
        var host = $"{location}-aiplatform.googleapis.com";
        var provider = await CreateAsync(client, Provider("VertexAI", $"https://{host}/v1/projects/my-project/locations/{location}", "GoogleServiceAccount", TestGoogleKey.Create(), "External"));
        await AddModelAsync(client, provider, "gemini-3.5-flash");
        await AddModelAsync(client, provider, "openai/gpt-oss-120b-maas");
        AdminFixture.ProviderLists["oauth2.googleapis.com"] = (HttpStatusCode.OK, """{"access_token":"token","expires_in":3600}""");
        AdminFixture.ProviderLists[host] = (HttpStatusCode.OK, """{"publisherModels":[{"name":"publishers/google/models/gemini-3.5-flash","versionId":"default"},{"name":"publishers/google/models/gemini-4-neon","versionId":"default"}]}""");

        var result = await DiscoverAsync(client, provider);
        result["models"]!.AsArray().Select(m => (m!["id"]!.GetValue<string>(), m["alreadyAdded"]!.GetValue<bool>())).ShouldBe([("gemini-3.5-flash", true), ("gemini-4-neon", false)]);
        result["unlisted"]!.AsArray().ShouldBeEmpty();

        AdminFixture.ProviderLists[host] = (HttpStatusCode.Forbidden, "{}");
        (await DiscoverAsync(client, provider, HttpStatusCode.BadGateway))["detail"]!.GetValue<string>().ShouldContain("roles/aiplatform.user");
        using var response = await client.GetAsync("/api/providers", Ct);
        var saved = (await AdminFixture.ReadAsync(response)).AsArray().Single(p => p!["id"]!.GetValue<Guid>() == provider["id"]!.GetValue<Guid>())!;
        (saved["modelsCheckedAt"], saved["modelsCheckError"], saved["unlistedCount"]!.GetValue<int>()).ShouldBe((null, null, 0));
    }
}

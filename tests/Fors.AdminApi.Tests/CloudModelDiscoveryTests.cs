using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Fors.AdminApi.Catalog.Discovery;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Security;
using Fors.ServiceDefaults;
using Fors.TestKit;

namespace Fors.AdminApi.Tests;

/// <summary>How the models of Amazon Bedrock, the Gemini API and Vertex AI are found.</summary>
public sealed class CloudModelDiscoveryTests
{
    private const string AccessKey = "AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private const string Stockholm = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string VertexEu = "https://aiplatform.eu.rep.googleapis.com/v1/projects/my-project/locations/eu";

    private static readonly CredentialProtector Protector = new(new EphemeralDataProtectionProvider());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Answers by address with what <paramref name="respond"/> returns: a body, or a status when there is none.</summary>
    private sealed class FakeCloud(Func<Uri, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        public List<(Uri Uri, Dictionary<string, string> Headers)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add((request.RequestUri!, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase)));
            }

            var (status, body) = respond(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static ProviderAccount Provider(ProviderType type, string baseUrl, ProviderAuthMode authMode, string credential, DataResidency residency = DataResidency.Eu) =>
        new() { Name = "cloud", Type = type, BaseUrl = baseUrl, AuthMode = authMode, EncryptedCredential = Protector.Protect(credential), Residency = residency };

    private static async Task<DiscoveryOutcome> DiscoverAsync(ProviderAccount provider, HttpMessageHandler handler, string? priceList = null)
    {
        using var http = new HttpClient(handler, disposeHandler: false);
        using var prices = JsonDocument.Parse(priceList ?? "{}");
        var list = ModelList.Parse(prices);
        return await ModelDiscovery.DiscoverAsync(provider, http, Protector, requireHttps: true, Ct, new DiscoverySources(ModelList: _ => Task.FromResult(list)));
    }

    // ---- Amazon Bedrock ----------------------------------------------------------------------------------

    private const string FoundationModels = """
        {"modelSummaries":[
          {"modelId":"anthropic.claude-opus-5-5","modelName":"Claude Opus 5.5","providerName":"Anthropic","inputModalities":["TEXT","IMAGE"],"outputModalities":["TEXT"],
           "inferenceTypesSupported":["INFERENCE_PROFILE"],"modelLifecycle":{"status":"ACTIVE"}},
          {"modelId":"amazon.nova-pro-v1:0","modelName":"Nova Pro","providerName":"Amazon","inputModalities":["TEXT","IMAGE","VIDEO"],"outputModalities":["TEXT"],
           "inferenceTypesSupported":["ON_DEMAND","INFERENCE_PROFILE"],"modelLifecycle":{"status":"LEGACY","endOfLifeTime":"2027-03-31T00:00:00Z"}},
          {"modelId":"openai.gpt-6.1-sol","modelName":"GPT-6.1 Sol","providerName":"OpenAI","inputModalities":["TEXT"],"outputModalities":["TEXT"],"inferenceTypesSupported":["INFERENCE_PROFILE"]},
          {"modelId":"amazon.titan-embed-text-v2:0","modelName":"Titan Text Embeddings V2","providerName":"Amazon","inputModalities":["TEXT"],"outputModalities":["EMBEDDING"],"inferenceTypesSupported":["ON_DEMAND"]},
          {"modelId":"amazon.titan-embed-image-v1","modelName":"Titan Multimodal Embeddings","providerName":"Amazon","inputModalities":["TEXT","IMAGE"],"outputModalities":["EMBEDDING"],"inferenceTypesSupported":["ON_DEMAND"]},
          {"modelId":"amazon.nova-canvas-v1:0","modelName":"Nova Canvas","providerName":"Amazon","inputModalities":["TEXT","IMAGE"],"outputModalities":["IMAGE"],"inferenceTypesSupported":["ON_DEMAND"]},
          {"modelId":"amazon.nova-sonic-v1:0","modelName":"Nova Sonic","providerName":"Amazon","inputModalities":["SPEECH"],"outputModalities":["SPEECH","TEXT"],"inferenceTypesSupported":["ON_DEMAND"]},
          {"modelId":"cohere.rerank-v3-5:0","modelName":"Rerank 3.5","providerName":"Cohere","inputModalities":["TEXT"],"outputModalities":["TEXT"],"inferenceTypesSupported":["ON_DEMAND"]},
          {"modelId":"amazon.nova-pro-v1:0:300k","modelName":"Nova Pro","providerName":"Amazon","inputModalities":["TEXT"],"outputModalities":["TEXT"],"inferenceTypesSupported":["PROVISIONED"]}]}
        """;

    private const string SystemProfiles = """
        {"inferenceProfileSummaries":[
          {"inferenceProfileId":"eu.anthropic.claude-opus-5-5","inferenceProfileName":"EU Anthropic Claude Opus 5.5","type":"SYSTEM_DEFINED","status":"ACTIVE",
           "models":[{"modelArn":"arn:aws:bedrock:eu-north-1::foundation-model/anthropic.claude-opus-5-5"},{"modelArn":"arn:aws:bedrock:eu-west-3::foundation-model/anthropic.claude-opus-5-5"}]},
          {"inferenceProfileId":"global.anthropic.claude-opus-5-5","inferenceProfileName":"Global Anthropic Claude Opus 5.5","type":"SYSTEM_DEFINED","status":"ACTIVE",
           "models":[{"modelArn":"arn:aws:bedrock:::foundation-model/anthropic.claude-opus-5-5"},{"modelArn":"arn:aws:bedrock:eu-north-1::foundation-model/anthropic.claude-opus-5-5"}]}],
         "nextToken":"page two/+="}
        """;

    private const string MoreSystemProfiles = """
        {"inferenceProfileSummaries":[
          {"inferenceProfileId":"eu.amazon.nova-pro-v1:0","inferenceProfileName":"EU Nova Pro","type":"SYSTEM_DEFINED","status":"ACTIVE",
           "models":[{"modelArn":"arn:aws:bedrock:eu-north-1::foundation-model/amazon.nova-pro-v1:0"}]},
          {"inferenceProfileId":"global.openai.gpt-6.1-sol","inferenceProfileName":"Global GPT-6.1 Sol","type":"SYSTEM_DEFINED","status":"ACTIVE",
           "models":[{"modelArn":"arn:aws:bedrock:::foundation-model/openai.gpt-6.1-sol"}]}]}
        """;

    /// <summary>The first sends requests out of the EU although nothing in its name says so.</summary>
    private const string ApplicationProfiles = """
        {"inferenceProfileSummaries":[
          {"inferenceProfileId":"ab12cd34","inferenceProfileName":"Finance Claude","type":"APPLICATION","status":"ACTIVE","inferenceProfileArn":"arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/ab12cd34",
           "models":[{"modelArn":"arn:aws:bedrock:us-east-1::foundation-model/anthropic.claude-opus-5-5"},{"modelArn":"arn:aws:bedrock:eu-north-1::foundation-model/anthropic.claude-opus-5-5"}]},
          {"inferenceProfileId":"ef56gh78","inferenceProfileName":"School Nova","type":"APPLICATION","status":"ACTIVE","inferenceProfileArn":"arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/ef56gh78",
           "models":[{"modelArn":"arn:aws:bedrock:eu-north-1::foundation-model/amazon.nova-pro-v1:0"}]}]}
        """;

    private static FakeCloud Aws() => new(uri => (HttpStatusCode.OK,
        uri.AbsolutePath == "/foundation-models" ? FoundationModels
        : uri.Query.Contains("type=APPLICATION", StringComparison.Ordinal) ? ApplicationProfiles
        : uri.Query.Contains("nextToken=", StringComparison.Ordinal) ? MoreSystemProfiles
        : SystemProfiles));

    [Fact]
    public async Task Bedrock_lists_the_models_and_inference_profiles_a_request_can_name()
    {
        using var aws = Aws();

        var found = await DiscoverAsync(Provider(ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.AwsAccessKey, AccessKey), aws);

        found.Models.Select(m => (m.Id, m.Kind, m.Residency)).ShouldBe(
        [
            ("amazon.nova-pro-v1:0", ModelKind.Chat, null),
            ("amazon.titan-embed-text-v2:0", ModelKind.Embedding, null),
            ("eu.amazon.nova-pro-v1:0", ModelKind.Chat, null),
            ("eu.anthropic.claude-opus-5-5", ModelKind.Chat, null),
            ("Finance-Claude", ModelKind.Chat, DataResidency.External), // one of its regions is in the US
            ("global.anthropic.claude-opus-5-5", ModelKind.Chat, DataResidency.External),
            ("global.openai.gpt-6.1-sol", ModelKind.Chat, DataResidency.External),
            ("School-Nova", ModelKind.Chat, null),
        ]);
        found.Listing.IsConclusive.ShouldBeTrue();

        var byId = found.Models.ToDictionary(m => m.Id);
        byId["eu.anthropic.claude-opus-5-5"].DisplayName.ShouldBe("EU Anthropic Claude Opus 5.5");
        byId["eu.anthropic.claude-opus-5-5"].UpstreamModel.ShouldBeNull();
        // The organisation's own profile is called by its ARN, which is no name for clients and does not say which model it is.
        var own = byId["Finance-Claude"];
        (own.UpstreamModel, own.BaseModel).ShouldBe(("arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/ab12cd34", "anthropic.claude-opus-5-5"));
        // A profile is retired with its model, and OpenAI's models keep their parameters.
        byId["eu.amazon.nova-pro-v1:0"].RetiresOn.ShouldBe(new DateOnly(2027, 3, 31));
        byId["global.openai.gpt-6.1-sol"].ParameterProfile.ShouldBe(ParameterProfile.OpenAIReasoning);
    }

    [Fact]
    public async Task Bedrock_is_asked_at_the_regions_control_plane_with_the_providers_credential()
    {
        using var signed = Aws();
        await DiscoverAsync(Provider(ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.AwsAccessKey, AccessKey), signed);
        signed.Requests.Count.ShouldBe(4);
        signed.Requests.ShouldAllBe(r => r.Uri.Host == "bedrock.eu-north-1.amazonaws.com" && r.Headers["Authorization"].StartsWith("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/", StringComparison.Ordinal));
        signed.Requests.ShouldAllBe(r => r.Headers["Authorization"].Contains("/eu-north-1/bedrock/aws4_request", StringComparison.Ordinal) && !r.Headers.Values.Any(v => v.Contains("wJalrXUtnFEMI", StringComparison.Ordinal)));
        signed.Requests.Select(r => r.Uri.PathAndQuery).ShouldContain("/inference-profiles?maxResults=1000&type=SYSTEM_DEFINED&nextToken=page%20two%2F%2B%3D");

        using var bearer = Aws();
        await DiscoverAsync(Provider(ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.Bearer, "bedrock-key"), bearer);
        bearer.Requests.ShouldAllBe(r => r.Headers["Authorization"] == "Bearer bedrock-key");
    }

    [Fact]
    public async Task Each_geography_of_a_Bedrock_model_has_its_own_list_price()
    {
        using var aws = Aws();
        var provider = Provider(ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.AwsAccessKey, AccessKey);
        provider.Deployments.Add(new ModelDeployment { Name = "claude", UpstreamModel = "eu.anthropic.claude-opus-5-5" });
        provider.Deployments.Add(new ModelDeployment { Name = "finance", UpstreamModel = "arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/ab12cd34" });

        var found = (await DiscoverAsync(provider, aws, """
            {"amazon-bedrock":{"models":{
              "eu.anthropic.claude-opus-5-5":{"cost":{"input":4.4,"output":22,"cache_read":0.22,"cache_write":5.5},"tool_call":true,"limit":{"context":1000000}},
              "global.anthropic.claude-opus-5-5":{"cost":{"input":4,"output":20}},
              "anthropic.claude-opus-5-5":{"cost":{"input":4.4,"output":22}}}}}
            """)).Models.ToDictionary(m => m.Id);

        found["eu.anthropic.claude-opus-5-5"].Price.ShouldBe(new PriceRates(4.4m, 0.22m, 22m, CacheWriteInputPerMillionUsd: 5.5m));
        found["eu.anthropic.claude-opus-5-5"].Features.ShouldBe(["tools"]);
        found["global.anthropic.claude-opus-5-5"].Price!.InputPerMillionUsd.ShouldBe(4m);
        found["Finance-Claude"].Price!.InputPerMillionUsd.ShouldBe(4.4m);
        found["eu.amazon.nova-pro-v1:0"].Price.ShouldBeNull();
        found.Values.Where(m => m.AlreadyAdded).Select(m => m.Id).ShouldBe(["eu.anthropic.claude-opus-5-5", "Finance-Claude"], ignoreOrder: true);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, Stockholm, "bedrock:ListInferenceProfiles")]
    [InlineData(HttpStatusCode.NotFound, Stockholm, "region")]
    [InlineData(HttpStatusCode.NotFound, "https://proxy.example.se/bedrock", "by hand")]
    public async Task A_refused_Bedrock_list_says_what_to_check(HttpStatusCode status, string baseUrl, string mentions)
    {
        using var aws = new FakeCloud(_ => (status, """{"message":"not for you: secret text"}"""));

        var fault = await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(Provider(ProviderType.AmazonBedrock, baseUrl, ProviderAuthMode.Bearer, "key"), aws));

        fault.Message.ShouldContain(mentions);
        fault.Message.ShouldContain(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        fault.Message.ShouldNotContain("secret text");
    }

    // ---- the Gemini API ----------------------------------------------------------------------------------

    [Fact]
    public async Task Gemini_lists_what_its_OpenAI_endpoint_can_be_called_for()
    {
        using var google = new FakeCloud(uri => (HttpStatusCode.OK, uri.Query.Contains("pageToken=next", StringComparison.Ordinal)
            ? """
              {"models":[
                {"name":"models/gemini-embedding-2","displayName":"Gemini Embedding 2","inputTokenLimit":8192,"supportedGenerationMethods":["embedContent"]},
                {"name":"models/veo-4","displayName":"Veo 4","supportedGenerationMethods":["predictLongRunning"]}]}
              """
            : """
              {"models":[
                {"name":"models/gemini-3.5-flash","displayName":"Gemini 3.5 Flash","inputTokenLimit":1048576,"outputTokenLimit":65536,"supportedGenerationMethods":["generateContent","countTokens"],"thinking":true},
                {"name":"models/gemini-3-pro-image","displayName":"Nano Banana Pro","inputTokenLimit":65536,"supportedGenerationMethods":["generateContent"]},
                {"name":"models/gemini-2.5-flash-preview-tts","displayName":"Gemini 2.5 Flash TTS","supportedGenerationMethods":["generateContent"]},
                {"name":"models/gemini-3.1-flash-live-preview","displayName":"Gemini 3.1 Flash Live","supportedGenerationMethods":["bidiGenerateContent"]}],
               "nextPageToken":"next"}
              """));

        var found = await DiscoverAsync(Provider(ProviderType.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai", ProviderAuthMode.Bearer, "google-key", DataResidency.External), google, """
            {"google":{"models":{"gemini-3.5-flash":{"cost":{"input":1.5,"output":7.5,"cache_read":0.15},"reasoning":true,"tool_call":true},"gemini-3-pro-image":{"cost":{"input":2,"output":12}}}}}
            """);

        found.Models.Select(m => (m.Id, m.DisplayName, m.Kind, m.ContextWindow)).ShouldBe(
        [
            ("gemini-3-pro-image", "Nano Banana Pro", ModelKind.Image, 65536),
            ("gemini-3.5-flash", "Gemini 3.5 Flash", ModelKind.Chat, 1048576),
            ("gemini-embedding-2", "Gemini Embedding 2", ModelKind.Embedding, 8192),
        ]);
        found.Models[1].Price.ShouldBe(new PriceRates(1.5m, 0.15m, 7.5m));
        found.Models[0].Price.ShouldBeNull(); // the list has the price of text only
        found.Listing.Ids.ShouldContain("veo-4"); // known to exist, though not offered
        google.Requests.Select(r => r.Uri.AbsoluteUri).ShouldBe(
        [
            "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000",
            "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000&pageToken=next",
        ]);
        google.Requests.ShouldAllBe(r => r.Headers["x-goog-api-key"] == "google-key" && !r.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Gemini_answers_400_to_a_wrong_key()
    {
        using var google = new FakeCloud(_ => (HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}"""));
        (await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(Provider(ProviderType.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai", ProviderAuthMode.Bearer, "wrong"), google)))
            .Message.ShouldBe("The provider answered 400. Check the API key.");
    }

    // ---- Vertex AI ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Vertex_AI_lists_Gemini_and_Claude_with_the_service_accounts_token()
    {
        using var google = new FakeCloud(uri => (HttpStatusCode.OK, uri.Host == "oauth2.googleapis.com" ? """{"access_token":"ya29.token","expires_in":3599}"""
            : uri.AbsolutePath.Contains("/anthropic/", StringComparison.Ordinal)
                ? """
                  {"publisherModels":[
                    {"name":"publishers/anthropic/models/claude-opus-5-5","versionId":"default","launchStage":"GA"},
                    {"name":"publishers/anthropic/models/claude-haiku-4-5","versionId":"20251001","launchStage":"GA"}]}
                  """
                : """
                  {"publisherModels":[
                    {"name":"publishers/google/models/gemini-3.5-flash","versionId":"default","launchStage":"GA"},
                    {"name":"publishers/google/models/gemini-3-pro-image","versionId":"default"},
                    {"name":"publishers/google/models/gemini-live-2.5-flash-native-audio","versionId":"default"},
                    {"name":"publishers/google/models/gemini-embedding-001","versionId":"default"},
                    {"name":"publishers/google/models/bert-base","versionId":"001"},
                    {"name":"publishers/google/models/imagen-4.0-generate-001","versionId":"001"}]}
                  """));
        var provider = Provider(ProviderType.VertexAI, VertexEu, ProviderAuthMode.GoogleServiceAccount, TestGoogleKey.Create());
        provider.Deployments.Add(new ModelDeployment { Name = "claude", UpstreamModel = "claude-haiku-4-5@20251001" });

        var found = await DiscoverAsync(provider, google, """
            {"google-vertex":{"models":{"gemini-3.5-flash":{"cost":{"input":1.5,"output":9}},"claude-opus-5-5@default":{"cost":{"input":4,"output":20}}}}}
            """);

        found.Models.Select(m => (m.Id, m.Kind, m.AlreadyAdded)).ShouldBe(
        [
            ("claude-haiku-4-5@20251001", ModelKind.Chat, true),
            ("claude-opus-5-5", ModelKind.Chat, false),
            ("gemini-3.5-flash", ModelKind.Chat, false),
            ("gemini-embedding-001", ModelKind.Embedding, false),
        ]);
        // The list has the prices of the global endpoint; the EU multi-region costs a tenth more.
        var opus = found.Models[1];
        (opus.Price!.InputPerMillionUsd, opus.Price.OutputPerMillionUsd).ShouldBe((4.4m, 22m));
        opus.PriceSource!.ShouldContain("google-vertex/claude-opus-5-5@default");

        google.Requests.Count(r => r.Uri.Host == "oauth2.googleapis.com").ShouldBe(1); // one token for both lists
        google.Requests.Where(r => r.Uri.Host != "oauth2.googleapis.com").Select(r => (r.Uri.AbsoluteUri, r.Headers["Authorization"])).ShouldBe(
        [
            ("https://aiplatform.eu.rep.googleapis.com/v1beta1/publishers/google/models?pageSize=100", "Bearer ya29.token"),
            ("https://aiplatform.eu.rep.googleapis.com/v1beta1/publishers/anthropic/models?pageSize=100", "Bearer ya29.token"),
        ], ignoreOrder: true);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Invalid JWT Signature."}""", "did not accept the service account's key (google_token:invalid_grant)")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", "oauth2.googleapis.com")]
    public async Task A_service_account_that_gets_no_token_is_told_apart_from_a_refused_list(HttpStatusCode status, string body, string mentions)
    {
        using var google = new FakeCloud(_ => (status, body));
        var fault = await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(Provider(ProviderType.VertexAI, VertexEu, ProviderAuthMode.GoogleServiceAccount, TestGoogleKey.Create()), google));
        fault.Status.ShouldBe(502);
        fault.Message.ShouldContain(mentions);
        fault.Message.ShouldNotContain("Invalid JWT");
    }

    [Fact]
    public async Task A_credential_of_another_kind_is_not_sent_anywhere()
    {
        using var google = new FakeCloud(_ => throw new InvalidOperationException("Nothing should be sent."));
        (await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(Provider(ProviderType.VertexAI, VertexEu, ProviderAuthMode.GoogleServiceAccount, "an-api-key"), google))).Message.ShouldContain("Enter it again");
        (await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(Provider(ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.AwsAccessKey, "an-api-key"), google))).Message.ShouldContain("Enter it again");
    }

    [Fact]
    public async Task A_list_with_more_pages_than_are_read_is_incomplete()
    {
        using var google = new FakeCloud(_ => (HttpStatusCode.OK, """{"models":[{"name":"models/gemini-3.5-flash","supportedGenerationMethods":["generateContent"]}],"nextPageToken":"again"}"""));
        var found = await DiscoverAsync(Provider(ProviderType.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai", ProviderAuthMode.Bearer, "key"), google);
        found.Listing.IsConclusive.ShouldBeFalse();
        google.Requests.Count.ShouldBe(20);
    }

    [Fact]
    public async Task An_answer_that_is_no_model_list_is_refused()
    {
        using var other = new FakeCloud(_ => (HttpStatusCode.OK, """{"status":"ok"}"""));
        foreach (var provider in new[]
        {
            Provider(ProviderType.Gemini, "https://proxy.example.se/v1beta/openai", ProviderAuthMode.Bearer, "key"),
            Provider(ProviderType.AmazonBedrock, "https://proxy.example.se", ProviderAuthMode.Bearer, "key"),
        })
        {
            (await Should.ThrowAsync<ApiFaultException>(() => DiscoverAsync(provider, other))).Message.ShouldBe("The provider returned no model list.");
        }
    }
}

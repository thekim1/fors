using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

public sealed class BedrockEndpointTests
{
    private const string Runtime = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string Sovereign = "https://bedrock-runtime.eusc-de-east-1.amazonaws.eu"; // the AWS European Sovereign Cloud
    private const string Profile = "arn:aws:bedrock:eu-north-1:123456789012:inference-profile/";
    private const string OwnProfile = "arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/a1b2c3";

    private static ModelDeployment Model(string upstream, ModelKind kind = ModelKind.Chat, string? baseModel = null) => new() { Name = upstream, UpstreamModel = upstream, Kind = kind, BaseModel = baseModel };

    [Theory]
    [InlineData(Runtime)]
    [InlineData(Runtime + "/")]
    [InlineData(Runtime + "/openai/v1")]
    [InlineData(Runtime + "/openai/v1/")]
    [InlineData(Runtime + "/anthropic/v1")]
    [InlineData(Runtime + "/model")]
    public void Requests_go_to_the_endpoint_whatever_path_was_copied_along(string baseUrl) => ProviderViews.RequestBaseUrl(ProviderType.AmazonBedrock, baseUrl).ShouldBe(Runtime);

    [Theory]
    [InlineData(Runtime, "eu-north-1")]
    [InlineData("https://BEDROCK-RUNTIME.EU-Central-1.amazonaws.com", "eu-central-1")]
    [InlineData("https://bedrock-runtime-fips.us-east-1.amazonaws.com", "us-east-1")]
    [InlineData("https://bedrock-runtime.eu-west-1.api.aws", "eu-west-1")]
    [InlineData("https://bedrock-runtime.us-gov-west-1.amazonaws.com", "us-gov-west-1")]
    [InlineData("https://vpce-0a1b2c3d-abcd1234.bedrock-runtime.eu-north-1.vpce.amazonaws.com", "eu-north-1")]
    [InlineData("https://bedrock.eu-north-1.amazonaws.com", "eu-north-1")]
    [InlineData(Sovereign, "eusc-de-east-1")]
    [InlineData("https://bedrock-runtime.eu.amazonaws.com", null)]
    [InlineData("https://proxy.example.se/bedrock-runtime.eu-north-1.amazonaws.com", null)]
    [InlineData("https://notbedrock.eu-north-1.amazonaws.com", null)]
    [InlineData("not an address", null)]
    public void The_region_is_in_the_host(string baseUrl, string? region) => BedrockEndpoint.Region(baseUrl).ShouldBe(region);

    [Theory]
    [InlineData(Runtime, "https://bedrock.eu-north-1.amazonaws.com")]
    [InlineData(Runtime + "/openai/v1", "https://bedrock.eu-north-1.amazonaws.com")]
    [InlineData("https://bedrock-runtime-fips.us-east-1.amazonaws.com", "https://bedrock-fips.us-east-1.amazonaws.com")]
    [InlineData("https://vpce-0a1b2c3d.bedrock-runtime.eu-north-1.vpce.amazonaws.com", "https://bedrock.eu-north-1.amazonaws.com")]
    [InlineData(Sovereign, "https://bedrock.eusc-de-east-1.amazonaws.eu")]
    [InlineData("http://localhost:4010/", "http://localhost:4010")]
    public void The_models_are_listed_at_the_control_plane(string baseUrl, string controlPlane) => BedrockEndpoint.ControlPlaneBaseUrl(baseUrl).ShouldBe(controlPlane);

    [Fact]
    public void The_other_endpoint_is_known_by_its_host()
    {
        BedrockEndpoint.IsMantle("https://bedrock-mantle.eu-north-1.api.aws/v1").ShouldBeTrue();
        BedrockEndpoint.IsMantle(Runtime).ShouldBeFalse();
        BedrockEndpoint.MantleBaseUrl(Runtime).ShouldBe("https://bedrock-mantle.eu-north-1.api.aws");
        BedrockEndpoint.MantleBaseUrl(Sovereign).ShouldBe("https://bedrock-mantle.eusc-de-east-1.api.amazonwebservices.eu");
        BedrockEndpoint.IsMantle(BedrockEndpoint.MantleBaseUrl(Sovereign)!).ShouldBeTrue();
        BedrockEndpoint.MantleBaseUrl("https://proxy.example.se").ShouldBeNull();
    }

    [Theory]
    [InlineData("anthropic.claude-sonnet-4-6", null)]
    [InlineData("eu.anthropic.claude-sonnet-4-6", "eu")]
    [InlineData("global.anthropic.claude-opus-5-5", "global")]
    [InlineData("us-gov.anthropic.claude-sonnet-4-5-20250929-v1:0", "us-gov")]
    [InlineData("apac.amazon.nova-pro-v1:0", "apac")]
    [InlineData("jp.anthropic.claude-sonnet-4-5-20250929-v1:0", "jp")]
    [InlineData(Profile + "eu.anthropic.claude-sonnet-4-6", "eu")]
    [InlineData(OwnProfile, null)]
    [InlineData("openai.gpt-5.6-v1:0", null)] // a version's dot is not a publisher's
    [InlineData("zai.glm-5.4", null)]
    [InlineData("us.openai.gpt-5.6-v1:0", "us")]
    [InlineData("ai21.jamba-1-5-large-v1:0", null)]
    public void A_profile_begins_with_its_geography(string modelId, string? geography) => BedrockEndpoint.Geography(modelId).ShouldBe(geography);

    [Theory]
    [InlineData("anthropic.claude-sonnet-4-6", BedrockApi.Claude)]
    [InlineData("eu.anthropic.claude-haiku-4-5-20251001-v1:0", BedrockApi.Claude)]
    [InlineData(Profile + "eu.anthropic.claude-sonnet-4-6", BedrockApi.Claude)]
    [InlineData("amazon.nova-pro-v1:0", BedrockApi.Converse)]
    [InlineData("eu.mistral.pixtral-large-2502-v1:0", BedrockApi.Converse)]
    [InlineData("meta.llama3-3-70b-instruct-v1:0", BedrockApi.Converse)]
    [InlineData("us.openai.gpt-5.6-v1:0", BedrockApi.OpenAI)]
    [InlineData("openai.gpt-oss-120b-1:0", BedrockApi.OpenAI)]
    [InlineData("global.xai.grok-4-7", BedrockApi.OpenAI)]
    [InlineData("us.zai.glm-5.4", BedrockApi.OpenAI)]
    [InlineData("zai.glm-4.7", BedrockApi.Converse)]
    [InlineData("us.moonshotai.kimi-k3", BedrockApi.OpenAI)]
    [InlineData("moonshot.kimi-k2-thinking", BedrockApi.Converse)]
    [InlineData(OwnProfile, BedrockApi.Converse)]
    [InlineData(Profile + "us.openai.gpt-5.6-v1:0", BedrockApi.Converse)] // the OpenAI-compatible API takes no ARN
    public void The_model_decides_the_API(string modelId, BedrockApi api) => BedrockEndpoint.Api(Model(modelId)).ShouldBe(api);

    [Fact]
    public void The_base_model_decides_for_an_ARN_that_says_nothing()
    {
        BedrockEndpoint.Api(Model(OwnProfile, baseModel: "anthropic.claude-sonnet-5-5")).ShouldBe(BedrockApi.Claude);
        BedrockEndpoint.Api(Model(OwnProfile, baseModel: "claude-sonnet-5-5")).ShouldBe(BedrockApi.Claude);
        BedrockEndpoint.ModelId(Model(OwnProfile, baseModel: "EU.anthropic.Claude-Sonnet-5-5")).ShouldBe("anthropic.claude-sonnet-5-5");
    }

    [Theory]
    [InlineData("amazon.titan-embed-text-v2:0", ModelKind.Embedding, BedrockApi.Embeddings)]
    [InlineData("eu.cohere.embed-v4:0", ModelKind.Embedding, BedrockApi.Embeddings)]
    [InlineData("amazon.titan-embed-image-v1", ModelKind.Embedding, BedrockApi.None)]
    [InlineData("twelvelabs.marengo-embed-3-0-v1:0", ModelKind.Embedding, BedrockApi.None)]
    [InlineData("amazon.nova-canvas-v1:0", ModelKind.Image, BedrockApi.None)]
    [InlineData("cohere.rerank-v3-5:0", ModelKind.Rerank, BedrockApi.None)]
    public void Another_kind_of_model_has_the_API_of_its_kind(string modelId, ModelKind kind, BedrockApi api) => BedrockEndpoint.Api(Model(modelId, kind)).ShouldBe(api);

    [Theory]
    [InlineData("anthropic.claude-sonnet-4-6", ModelKind.Chat, ProviderCapabilities.ChatCompletions | ProviderCapabilities.AnthropicMessages | ProviderCapabilities.Streaming)]
    [InlineData("us.openai.gpt-5.6-v1:0", ModelKind.Chat, ProviderCapabilities.ChatCompletions | ProviderCapabilities.Responses | ProviderCapabilities.Streaming)]
    [InlineData("openai.gpt-oss-120b-1:0", ModelKind.Chat, ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming)]
    [InlineData("amazon.nova-pro-v1:0", ModelKind.Chat, ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming)]
    [InlineData("amazon.titan-embed-text-v2:0", ModelKind.Embedding, ProviderCapabilities.Embeddings)]
    [InlineData("amazon.nova-canvas-v1:0", ModelKind.Image, ProviderCapabilities.None)]
    public void A_model_offers_what_its_API_does(string modelId, ModelKind kind, ProviderCapabilities capabilities) => BedrockEndpoint.Capabilities(Model(modelId, kind)).ShouldBe(capabilities);

    [Theory]
    [InlineData("anthropic.claude-3-haiku-20240307-v1:0", true)]
    [InlineData("eu.anthropic.claude-sonnet-4-20250514-v1:0", true)]
    [InlineData("eu.anthropic.claude-haiku-4-5-20251001-v1:0", true)]
    [InlineData("eu.anthropic.claude-opus-4-6-v1", true)]
    [InlineData("eu.anthropic.claude-sonnet-4-6", true)]
    [InlineData("eu.anthropic.claude-opus-4-7", false)]
    [InlineData("eu.anthropic.claude-sonnet-5", false)]
    [InlineData("global.anthropic.claude-opus-5-5", false)]
    [InlineData("claude", false)] // not known: the other endpoint has the newer models, which are most
    public void The_runtime_endpoint_counts_tokens_up_to_version_4_6(string modelId, bool counts) => BedrockEndpoint.CountsTokens(Model(modelId)).ShouldBe(counts);

    [Theory]
    [InlineData(Runtime, null, false)]
    [InlineData(Runtime, "anthropic.claude-sonnet-4-6", false)]
    [InlineData(Runtime, "eu.anthropic.claude-sonnet-4-6", false)]
    [InlineData(Runtime, Profile + "eu.anthropic.claude-sonnet-4-6", false)]
    [InlineData(Runtime, "global.anthropic.claude-sonnet-4-6", true)]
    [InlineData(Runtime, "us.anthropic.claude-sonnet-4-6", true)]
    [InlineData(Runtime, OwnProfile, false)] // it does not say: the admin's word stands
    [InlineData("https://bedrock-runtime.us-east-1.amazonaws.com", null, true)]
    [InlineData("https://bedrock-runtime.eu-west-2.amazonaws.com", null, true)] // London
    [InlineData("https://bedrock-runtime.eu-central-2.amazonaws.com", null, true)] // Zurich
    [InlineData(Sovereign, null, false)]
    [InlineData(Sovereign, "google.gemma-4-31b", false)]
    [InlineData("https://proxy.example.se", null, false)]
    public void A_region_and_a_geography_say_whether_data_can_leave_the_EU(string baseUrl, string? modelId, bool may) => BedrockEndpoint.MayLeaveEu(baseUrl, modelId).ShouldBe(may);
}

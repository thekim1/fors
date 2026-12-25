using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

/// <summary>What a model of a provider can be called for, and whether the provider or the model can promise to stay in the EU.</summary>
public sealed class ProviderViewsTests
{
    private const string Stockholm = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string Eu = "https://aiplatform.eu.rep.googleapis.com/v1/projects/p/locations/eu";
    private const string Global = "https://aiplatform.googleapis.com/v1/projects/p/locations/global";

    private static ProviderAccount Provider(ProviderType type, string baseUrl) => new()
    {
        Id = Guid.NewGuid(), Name = "provider", Type = type, BaseUrl = baseUrl, AuthMode = ProviderAuthMode.Bearer, EncryptedCredential = "protected", Residency = DataResidency.Eu, TimeoutSeconds = 60,
    };

    private static ModelDeployment Model(string upstream, DataResidency? residency = null) => new() { Name = upstream, UpstreamModel = upstream, Kind = ModelKind.Chat, Residency = residency };

    [Fact]
    public void A_model_of_a_platform_is_called_for_what_its_API_serves()
    {
        var bedrock = Provider(ProviderType.AmazonBedrock, Stockholm);
        var claude = ProviderViews.Of(bedrock, Model("eu.anthropic.claude-sonnet-4-6"));
        claude.Supports(GatewayEndpoint.AnthropicMessages).ShouldBeTrue();
        claude.Supports(GatewayEndpoint.Responses).ShouldBeFalse();
        var nova = ProviderViews.Of(bedrock, Model("eu.amazon.nova-pro-v1:0"));
        nova.Supports(GatewayEndpoint.ChatCompletions).ShouldBeTrue();
        nova.Supports(GatewayEndpoint.AnthropicMessages).ShouldBeFalse();

        // The same provider, so its credentials, health, circuit and usage are one.
        (nova.Id, nova.Name, nova.Type, nova.BaseUrl, nova.EncryptedCredential, nova.AuthMode).ShouldBe((bedrock.Id, bedrock.Name, bedrock.Type, bedrock.BaseUrl, bedrock.EncryptedCredential, bedrock.AuthMode));
        bedrock.SupportedCapabilities.HasFlag(ProviderCapabilities.Responses).ShouldBeTrue();
    }

    [Fact]
    public void A_model_can_have_a_residency_of_its_own()
    {
        var bedrock = Provider(ProviderType.AmazonBedrock, Stockholm);
        ProviderViews.Of(bedrock, Model("global.anthropic.claude-opus-5-5", DataResidency.External)).Residency.ShouldBe(DataResidency.External);
        ProviderViews.Of(bedrock, Model("eu.anthropic.claude-opus-5-5")).Residency.ShouldBe(DataResidency.Eu);
    }

    [Theory]
    [InlineData(ProviderType.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai")]
    [InlineData(ProviderType.OpenAI, "https://api.openai.com/v1")]
    public void A_provider_with_one_API_is_its_own_view(ProviderType type, string baseUrl)
    {
        var provider = Provider(type, baseUrl);
        ProviderViews.Of(provider, Model("model")).ShouldBeSameAs(provider);
        ProviderViews.Capabilities(provider, Model("model")).ShouldBe(provider.SupportedCapabilities);
    }

    [Theory]
    [InlineData(ProviderType.AmazonBedrock, Stockholm, null)]
    [InlineData(ProviderType.AmazonBedrock, "https://bedrock-runtime.us-east-1.amazonaws.com", "us-east-1")]
    [InlineData(ProviderType.AmazonBedrock, "https://bedrock-runtime.eu-west-2.amazonaws.com", "eu-west-2")]
    [InlineData(ProviderType.AmazonBedrock, "https://proxy.example.se", null)] // not known: the admin's word stands
    [InlineData(ProviderType.VertexAI, Eu, null)]
    [InlineData(ProviderType.VertexAI, Global, "global")]
    [InlineData(ProviderType.Gemini, GeminiEndpoint.DefaultBaseUrl, "any country")]
    [InlineData(ProviderType.OpenAI, "https://api.openai.com/v1", null)]
    public void An_address_can_contradict_that_everything_stays_in_the_EU(ProviderType type, string baseUrl, string? mentions)
    {
        var provider = Provider(type, baseUrl);
        var problem = ProviderViews.ResidencyProblem(provider);
        if (mentions is null)
        {
            problem.ShouldBeNull();
        }
        else
        {
            problem!.ShouldContain(mentions);
            provider.Residency = DataResidency.External;
            ProviderViews.ResidencyProblem(provider).ShouldBeNull();
        }
    }

    [Fact]
    public void So_can_a_models_id()
    {
        var bedrock = Provider(ProviderType.AmazonBedrock, Stockholm);
        ProviderViews.ResidencyProblem(bedrock, Model("eu.anthropic.claude-opus-5-5")).ShouldBeNull();
        ProviderViews.ResidencyProblem(bedrock, Model("amazon.nova-micro-v1:0")).ShouldBeNull();
        ProviderViews.ResidencyProblem(bedrock, Model("global.anthropic.claude-opus-5-5"))!.ShouldContain("global.anthropic.claude-opus-5-5");
        ProviderViews.ResidencyProblem(bedrock, Model("global.anthropic.claude-opus-5-5", DataResidency.External)).ShouldBeNull();
        ProviderViews.ResidencyProblem(Provider(ProviderType.VertexAI, Global), Model("gemini-4-neon"))!.ShouldContain("global");

        // A model that claims more than its provider is judged by the same facts.
        var external = Provider(ProviderType.AmazonBedrock, "https://bedrock-runtime.us-east-1.amazonaws.com");
        external.Residency = DataResidency.External;
        ProviderViews.ResidencyProblem(external, Model("eu.anthropic.claude-opus-5-5", DataResidency.Eu))!.ShouldContain("us-east-1");
    }

    [Theory]
    [InlineData(ProviderType.AmazonBedrock, "https://proxy.example.se", "Amazon")]
    [InlineData(ProviderType.VertexAI, Eu, "Google")]
    [InlineData(ProviderType.Gemini, GeminiEndpoint.DefaultBaseUrl, "Google")]
    [InlineData(ProviderType.Anthropic, "https://api.anthropic.com/v1", null)]
    public void Amazons_and_Googles_models_never_run_on_premises(ProviderType type, string baseUrl, string? mentions)
    {
        var provider = Provider(type, baseUrl);
        provider.Residency = DataResidency.OnPrem;
        if (mentions is null)
        {
            ProviderViews.ResidencyProblem(provider).ShouldBeNull();
        }
        else
        {
            ProviderViews.ResidencyProblem(provider)!.ShouldStartWith(mentions);
        }
    }

    [Theory]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, Stockholm, null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.AwsAccessKey, Stockholm, null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.AwsAccessKey, "https://vpce-0abc.bedrock-runtime.eu-north-1.vpce.amazonaws.com", null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.AwsAccessKey, "https://bedrock-runtime.eusc-de-east-1.amazonaws.eu", null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://bedrock.eusc-de-east-1.amazonaws.eu", "https://bedrock-runtime.eusc-de-east-1.amazonaws.eu")]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://bedrock-runtime.eu.amazonaws.com", "one AWS region")]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://proxy.example.se/bedrock", null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://proxy.example.se/bedrock-runtime.amazonaws.com", null)]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.AwsAccessKey, "https://proxy.example.se/bedrock", "https://bedrock-runtime.<region>.amazonaws.com")]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://bedrock-mantle.eu-north-1.api.aws/v1", "OpenAI-compatible")]
    [InlineData(ProviderType.AmazonBedrock, ProviderAuthMode.Bearer, "https://bedrock.eu-north-1.amazonaws.com", "https://bedrock-runtime.eu-north-1.amazonaws.com")]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, Eu, null)]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, Global + "/endpoints/openapi", null)]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, "https://europe-west1-aiplatform.googleapis.com/v1beta1/projects/p/locations/europe-west1", null)]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, "https://proxy.example.se/vertex/projects/p/locations/eu", null)]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, "https://aiplatform.googleapis.com", "https://aiplatform.eu.rep.googleapis.com/v1/projects/<project>/locations/eu")]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, "https://aiplatform.googleapis.com/v1/projects/p/locations/europe-west1", "https://europe-west1-aiplatform.googleapis.com/v1/projects/p/locations/europe-west1")]
    [InlineData(ProviderType.VertexAI, ProviderAuthMode.GoogleServiceAccount, "https://aiplatform.eu.rep.googleapis.com/projects/p/locations/eu", Eu)] // without the API version
    [InlineData(ProviderType.Gemini, ProviderAuthMode.Bearer, GeminiEndpoint.DefaultBaseUrl, null)]
    [InlineData(ProviderType.OpenAICompatible, ProviderAuthMode.Bearer, "https://bedrock-mantle.eu-north-1.api.aws/v1", null)]
    public void A_wrong_address_is_met_with_the_right_one(ProviderType type, ProviderAuthMode authMode, string baseUrl, string? mentions)
    {
        var problem = ProviderViews.AddressProblem(type, authMode, baseUrl);
        if (mentions is null)
        {
            problem.ShouldBeNull();
        }
        else
        {
            problem!.ShouldContain(mentions);
        }
    }

    [Fact]
    public void Amazon_and_Google_fix_how_they_are_authenticated()
    {
        ProviderTypes.AuthModes(ProviderType.VertexAI).ShouldBe([ProviderAuthMode.GoogleServiceAccount]);
        ProviderTypes.AuthModes(ProviderType.Gemini).ShouldBe([ProviderAuthMode.Bearer]);
        ProviderTypes.AuthModes(ProviderType.AmazonBedrock).ShouldBe([ProviderAuthMode.Bearer, ProviderAuthMode.AwsAccessKey]);
        foreach (var type in Enum.GetValues<ProviderType>().Except([ProviderType.VertexAI, ProviderType.Gemini, ProviderType.AmazonBedrock]))
        {
            ProviderTypes.AuthModes(type).ShouldBe([ProviderAuthMode.None, ProviderAuthMode.Bearer, ProviderAuthMode.ApiKeyHeader, ProviderAuthMode.XApiKeyHeader], type.ToString());
        }
    }
}

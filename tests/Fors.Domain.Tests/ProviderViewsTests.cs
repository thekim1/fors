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
    [InlineData(ProviderType.OpenAI, "https://api.openai.com/v1", null)]
    public void An_address_can_contradict_that_everything_stays_in_the_EU(ProviderType type, string baseUrl, string? mentions)
    {
        var problem = ProviderViews.EuClaimProblem(Provider(type, baseUrl));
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
    public void So_can_a_models_id()
    {
        var bedrock = Provider(ProviderType.AmazonBedrock, Stockholm);
        ProviderViews.EuClaimProblem(bedrock, Model("eu.anthropic.claude-opus-5-5")).ShouldBeNull();
        ProviderViews.EuClaimProblem(bedrock, Model("amazon.nova-micro-v1:0")).ShouldBeNull();
        ProviderViews.EuClaimProblem(bedrock, Model("global.anthropic.claude-opus-5-5"))!.ShouldContain("global.anthropic.claude-opus-5-5");
        ProviderViews.EuClaimProblem(Provider(ProviderType.VertexAI, Global), Model("gemini-4-flash"))!.ShouldContain("global");
    }
}

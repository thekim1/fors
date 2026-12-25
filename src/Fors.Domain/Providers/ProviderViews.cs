using Fors.Domain.Entities;

namespace Fors.Domain.Providers;

/// <summary>
/// How a provider is called for each of its models. Most providers serve every model at one address through one API. Azure AI
/// Foundry, Amazon Bedrock and Vertex AI serve some models through another API than the rest, so what a model can be called
/// for, and sometimes its address, depends on the model. The gateway asks here when it loads the catalogue and the admin API
/// when it shows what a model offers, so both have the same answer.
/// </summary>
public static class ProviderViews
{
    /// <summary>The base URL requests are sent to, from the address the admin entered.</summary>
    public static string RequestBaseUrl(ProviderType type, string baseUrl) => type switch
    {
        ProviderType.AmazonBedrock => BedrockEndpoint.RequestBaseUrl(baseUrl),
        ProviderType.VertexAI => VertexEndpoint.RequestBaseUrl(baseUrl),
        ProviderType.Gemini => GeminiEndpoint.RequestBaseUrl(baseUrl),
        _ => FoundryEndpoint.RequestBaseUrl(type, baseUrl),
    };

    /// <summary>What <paramref name="deployment"/> can be called for, before its kind narrows it further.</summary>
    public static ProviderCapabilities Capabilities(ProviderAccount provider, ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.Type switch
        {
            ProviderType.AzureAIFoundry => FoundryEndpoint.Capabilities(provider, deployment),
            ProviderType.AmazonBedrock => BedrockEndpoint.Capabilities(deployment),
            ProviderType.VertexAI => VertexEndpoint.Capabilities(deployment),
            _ => provider.SupportedCapabilities,
        };
    }

    /// <summary>
    /// The provider as the gateway calls <paramref name="deployment"/>: a Foundry reranker through
    /// <see cref="FoundryEndpoint.RerankView"/> (the provider itself, which serves no Rerank, when it has no address), Claude on
    /// Foundry through <see cref="FoundryEndpoint.AnthropicView"/>, a Bedrock or Vertex AI model with only what its API serves,
    /// anything else through the provider; with the deployment's own residency when it has one
    /// (<see cref="ModelDeployment.Residency"/>). <paramref name="provider"/> is returned itself when nothing differs.
    /// </summary>
    public static ProviderAccount Of(ProviderAccount provider, ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(deployment);
        var view = provider.Type switch
        {
            ProviderType.AzureAIFoundry when FoundryEndpoint.IsRerank(provider, deployment) => FoundryEndpoint.RerankView(provider, deployment) ?? provider,
            ProviderType.AzureAIFoundry when FoundryEndpoint.IsClaude(provider, deployment) => FoundryEndpoint.AnthropicView(provider),
            ProviderType.AmazonBedrock or ProviderType.VertexAI =>
                provider.View(provider.Type, provider.BaseUrl, provider.AuthMode, Capabilities(provider, deployment), provider.Residency),
            _ => provider,
        };
        return deployment.Residency is { } residency && residency != view.Residency
            ? view.View(view.Type, view.BaseUrl, view.AuthMode, view.SupportedCapabilities, residency)
            : view;
    }

    /// <summary>What is wrong with the address of a provider at Amazon or Google, worded for the admin who entered it; null when nothing is.</summary>
    public static string? AddressProblem(ProviderType type, ProviderAuthMode authMode, string baseUrl) => type switch
    {
        ProviderType.AmazonBedrock => BedrockEndpoint.AddressProblem(baseUrl, signs: authMode == ProviderAuthMode.AwsAccessKey),
        ProviderType.VertexAI => VertexEndpoint.AddressProblem(baseUrl),
        _ => null,
    };

    /// <summary>
    /// Why <paramref name="provider"/> cannot have the data residency it is given, or null. A claim that the type, the
    /// address or a model's id contradicts would let a key that is limited to on-premises models or to the EU send personal
    /// data further, so it is refused when it is saved. Only what Amazon's and Google's addresses, ids and terms state is
    /// judged; for other providers the admin's word stands.
    /// </summary>
    public static string? ResidencyProblem(ProviderAccount provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return ResidencyProblem(provider, provider.Residency, null);
    }

    /// <summary>As <see cref="ResidencyProblem(ProviderAccount)"/> for the residency one of the provider's models has, its own or the provider's.</summary>
    public static string? ResidencyProblem(ProviderAccount provider, ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(deployment);
        return ResidencyProblem(provider, deployment.EffectiveResidency(provider), deployment.UpstreamModel);
    }

    private static string? ResidencyProblem(ProviderAccount provider, DataResidency claimed, string? upstreamModel)
    {
        if (claimed == DataResidency.External || provider.Type is not (ProviderType.AmazonBedrock or ProviderType.VertexAI or ProviderType.Gemini))
        {
            return null;
        }

        if (claimed == DataResidency.OnPrem)
        {
            return $"{(provider.Type == ProviderType.AmazonBedrock ? "Amazon" : "Google")} runs these models, so the data leaves your premises. Set the data residency to EU or External.";
        }

        return provider.Type switch
        {
            ProviderType.AmazonBedrock when BedrockEndpoint.MayLeaveEu(provider.BaseUrl, null) =>
                $"The AWS region {BedrockEndpoint.Region(provider.BaseUrl)} is not in the EU/EEA. Choose another region, or set the data residency to External.",
            ProviderType.AmazonBedrock when upstreamModel is not null && BedrockEndpoint.MayLeaveEu(provider.BaseUrl, upstreamModel) =>
                $"The inference profile {upstreamModel} may process data outside the EU/EEA. Use the model's eu. profile, or set the model's data residency to External.",
            ProviderType.VertexAI when VertexEndpoint.MayLeaveEu(provider.BaseUrl) =>
                $"The location {VertexEndpoint.LocationName(provider.BaseUrl)} may process data outside the EU/EEA. Choose eu or a region in the EU/EEA, or set the data residency to External.",
            ProviderType.Gemini =>
                "Google may process requests to the Gemini API in any country. Set the data residency to External, or use Vertex AI in the location eu or in a region in the EU/EEA.",
            _ => null,
        };
    }
}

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

    /// <summary>
    /// Why <paramref name="provider"/> cannot claim to process everything inside the EU/EEA, or null. A claim that the address
    /// or the model id contradicts would let a key that is limited to the EU send personal data out of it, so it is refused
    /// when it is saved. Only what Google's and Amazon's addresses and ids state is judged; for other providers the admin's
    /// word stands.
    /// </summary>
    public static string? EuClaimProblem(ProviderAccount provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.Type switch
        {
            ProviderType.AmazonBedrock when BedrockEndpoint.MayLeaveEu(provider.BaseUrl, null) =>
                $"The AWS region {BedrockEndpoint.Region(provider.BaseUrl)} is not in the EU/EEA. Choose another region, or set the data residency to External.",
            ProviderType.VertexAI when VertexEndpoint.MayLeaveEu(provider.BaseUrl) =>
                $"The location {VertexEndpoint.LocationName(provider.BaseUrl)} may process data outside the EU/EEA. Choose eu or a region in the EU/EEA, or set the data residency to External.",
            _ => null,
        };
    }

    /// <summary>As <see cref="EuClaimProblem(ProviderAccount)"/> for one model of the provider.</summary>
    public static string? EuClaimProblem(ProviderAccount provider, ModelDeployment deployment)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(deployment);
        return EuClaimProblem(provider)
            ?? (provider.Type == ProviderType.AmazonBedrock && BedrockEndpoint.MayLeaveEu(provider.BaseUrl, deployment.UpstreamModel)
                ? $"The inference profile {deployment.UpstreamModel} may process data outside the EU/EEA. Use the model's eu. profile, or set the model's data residency to External."
                : null);
    }
}

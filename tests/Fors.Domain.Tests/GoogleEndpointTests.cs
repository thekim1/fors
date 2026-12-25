using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

/// <summary>The addresses and model names of the Gemini API and Vertex AI.</summary>
public sealed class GoogleEndpointTests
{
    private const string Location = "https://europe-west1-aiplatform.googleapis.com/v1/projects/my-project/locations/europe-west1";

    private static ModelDeployment Model(string upstream, ModelKind kind = ModelKind.Chat, string? baseModel = null) => new() { Name = upstream, UpstreamModel = upstream, Kind = kind, BaseModel = baseModel };

    [Theory]
    [InlineData("https://generativelanguage.googleapis.com", GeminiEndpoint.DefaultBaseUrl)]
    [InlineData("https://generativelanguage.googleapis.com/", GeminiEndpoint.DefaultBaseUrl)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta", GeminiEndpoint.DefaultBaseUrl)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai/", GeminiEndpoint.DefaultBaseUrl)]
    [InlineData("https://proxy.example.se/gemini/", "https://proxy.example.se/gemini")]
    public void The_Gemini_API_is_called_at_its_OpenAI_path(string baseUrl, string expected) => ProviderViews.RequestBaseUrl(ProviderType.Gemini, baseUrl).ShouldBe(expected);

    [Theory]
    [InlineData(Location)]
    [InlineData(Location + "/")]
    [InlineData(Location + "/endpoints/openapi")]
    [InlineData(Location + "/endpoints/openapi/chat/completions")]
    [InlineData(Location + "/publishers/anthropic/models/claude-sonnet-5-5:rawPredict")]
    public void Vertex_AI_is_called_at_the_location_whatever_was_copied_along(string baseUrl) => ProviderViews.RequestBaseUrl(ProviderType.VertexAI, baseUrl).ShouldBe(Location);

    [Theory]
    [InlineData(Location, "my-project", "europe-west1", false)]
    [InlineData("https://aiplatform.googleapis.com/v1/projects/p/locations/global/endpoints/openapi", "p", "global", true)]
    [InlineData("https://aiplatform.eu.rep.googleapis.com/v1/projects/p/locations/eu", "p", "eu", false)]
    [InlineData("https://aiplatform.us.rep.googleapis.com/v1/projects/p/locations/us", "p", "us", true)]
    [InlineData("https://europe-west2-aiplatform.googleapis.com/v1/projects/p/locations/europe-west2", "p", "europe-west2", true)] // London
    [InlineData("https://europe-west6-aiplatform.googleapis.com/v1/projects/p/locations/europe-west6", "p", "europe-west6", true)] // Zurich
    [InlineData("https://proxy.example.se/vertex", null, null, false)]
    public void The_address_names_the_project_and_the_location(string baseUrl, string? project, string? location, bool mayLeaveEu)
    {
        VertexEndpoint.ProjectName(baseUrl).ShouldBe(project);
        VertexEndpoint.LocationName(baseUrl).ShouldBe(location);
        VertexEndpoint.MayLeaveEu(baseUrl).ShouldBe(mayLeaveEu);
    }

    [Theory]
    [InlineData("gemini-4-flash", "google/gemini-4-flash", "gemini-4-flash")]
    [InlineData("google/gemini-4-flash", "google/gemini-4-flash", "gemini-4-flash")]
    [InlineData("openai/gpt-oss-120b-maas", "openai/gpt-oss-120b-maas", "gpt-oss-120b-maas")]
    public void A_model_is_written_with_and_without_its_publisher(string upstream, string publisherModel, string modelId)
    {
        VertexEndpoint.PublisherModel(upstream).ShouldBe(publisherModel);
        VertexEndpoint.ModelId(upstream).ShouldBe(modelId);
    }

    [Theory]
    [InlineData("claude-sonnet-5-5", ModelKind.Chat, null, ProviderCapabilities.ChatCompletions | ProviderCapabilities.AnthropicMessages | ProviderCapabilities.Streaming)]
    [InlineData("anthropic/claude-haiku-4-5@20251001", ModelKind.Chat, null, ProviderCapabilities.ChatCompletions | ProviderCapabilities.AnthropicMessages | ProviderCapabilities.Streaming)]
    [InlineData("gemini-4-flash", ModelKind.Chat, null, ProviderCapabilities.ChatCompletions | ProviderCapabilities.Streaming)]
    [InlineData("text-embedding-005", ModelKind.Embedding, null, ProviderCapabilities.Embeddings)]
    public void The_model_decides_what_Vertex_AI_offers(string upstream, ModelKind kind, string? baseModel, ProviderCapabilities capabilities) =>
        VertexEndpoint.Capabilities(Model(upstream, kind, baseModel)).ShouldBe(capabilities);

    [Theory]
    [InlineData("gemini-1.5-pro", false)]
    [InlineData("gemini-2.5-flash", false)]
    [InlineData("gemini-3-pro-preview", true)]
    [InlineData("google/gemini-4-flash", true)]
    [InlineData("gemma-4-31b-it", false)]
    [InlineData("claude-sonnet-5-5", false)]
    public void Newer_Gemini_models_want_their_thoughts_back(string upstream, bool needs) => GeminiEndpoint.NeedsThoughtSignatures(Model(upstream)).ShouldBe(needs);

    [Theory]
    [InlineData("global", "https://aiplatform.googleapis.com/v1/projects/p/locations/global")]
    [InlineData("eu", "https://aiplatform.eu.rep.googleapis.com/v1/projects/p/locations/eu")]
    [InlineData("us", "https://aiplatform.us.rep.googleapis.com/v1/projects/p/locations/us")]
    [InlineData("europe-north1", "https://europe-north1-aiplatform.googleapis.com/v1/projects/p/locations/europe-north1")]
    public void Each_kind_of_location_has_a_host_of_its_own(string location, string address)
    {
        VertexEndpoint.BaseUrl("p", location).ShouldBe(address);
        VertexEndpoint.AddressProblem(address).ShouldBeNull();
        VertexEndpoint.LocationName(address).ShouldBe(location);
        VertexEndpoint.ProjectName(address).ShouldBe("p");
    }

    [Theory]
    [InlineData("eu", "claude-opus-5-5", true)]
    [InlineData("europe-west1", "claude-sonnet-4-6", true)]
    [InlineData("us", "publishers/anthropic/models/claude-haiku-4-5@20251001", true)]
    [InlineData("eu", "claude-opus-4-5@20251101", true)]
    [InlineData("eu", "claude-opus-4-1@20250805", false)]
    [InlineData("eu", "claude-sonnet-4@20250514", false)]
    [InlineData("eu", "gemini-3.5-flash", true)]
    [InlineData("eu", "google/gemini-4-neon", true)]
    [InlineData("eu", "gemini-3.1-pro-preview", false)] // not generally available
    [InlineData("eu", "gemini-2.5-flash", false)]
    [InlineData("eu", "gemini-embedding-001", false)]
    [InlineData("eu", "openai/gpt-oss-120b-maas", false)]
    [InlineData("global", "claude-opus-5-5", false)]
    [InlineData("global", "gemini-3.5-flash", false)]
    public void A_location_costs_a_tenth_more_than_global_for_newer_models(string location, string model, bool more) =>
        VertexEndpoint.PriceFactor(VertexEndpoint.BaseUrl("p", location), model).ShouldBe(more ? 1.1m : 1m);
}

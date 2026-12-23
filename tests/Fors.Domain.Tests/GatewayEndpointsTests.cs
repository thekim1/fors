using Fors.Domain.Entities;
using Fors.Domain.Routing;

namespace Fors.Domain.Tests;

public class GatewayEndpointsTests
{
    [Fact]
    public void Every_endpoint_has_an_entry_at_its_own_index()
    {
        foreach (var endpoint in Enum.GetValues<GatewayEndpoint>())
        {
            var info = GatewayEndpoints.Info(endpoint);
            info.ShouldNotBeNull();
            info.Endpoint.ShouldBe(endpoint);
            info.ClientPath.ShouldStartWith("/v1/");
            info.RoutingName.ShouldNotBeNullOrWhiteSpace();
        }

        GatewayEndpoints.All.Count.ShouldBe(Enum.GetValues<GatewayEndpoint>().Length);
        GatewayEndpoints.All.Select(e => e.RoutingName).ShouldBeUnique();
        GatewayEndpoints.All.Select(e => e.ClientPath).ShouldBeUnique();
        Should.Throw<ArgumentOutOfRangeException>(() => GatewayEndpoints.Info((GatewayEndpoint)999));
    }

    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, "chat_completions", "/v1/chat/completions", "chat/completions")]
    [InlineData(GatewayEndpoint.Embeddings, "embeddings", "/v1/embeddings", "embeddings")]
    [InlineData(GatewayEndpoint.Responses, "responses", "/v1/responses", "responses")]
    [InlineData(GatewayEndpoint.AnthropicMessages, "anthropic_messages", "/v1/messages", "messages")]
    [InlineData(GatewayEndpoint.Models, "models", "/v1/models", null)]
    [InlineData(GatewayEndpoint.AudioTranscriptions, "audio_transcriptions", "/v1/audio/transcriptions", "audio/transcriptions")]
    [InlineData(GatewayEndpoint.AudioTranslations, "audio_translations", "/v1/audio/translations", "audio/translations")]
    [InlineData(GatewayEndpoint.Realtime, "realtime", "/v1/realtime", "realtime")]
    [InlineData(GatewayEndpoint.RealtimeTranslations, "realtime_translations", "/v1/realtime/translations", "realtime/translations")]
    [InlineData(GatewayEndpoint.ImageGenerations, "image_generations", "/v1/images/generations", "images/generations")]
    [InlineData(GatewayEndpoint.ImageEdits, "image_edits", "/v1/images/edits", "images/edits")]
    [InlineData(GatewayEndpoint.Rerank, "rerank", "/v1/rerank", "rerank")]
    [InlineData(GatewayEndpoint.AudioSpeech, "audio_speech", "/v1/audio/speech", "audio/speech")]
    [InlineData(GatewayEndpoint.DocumentConversion, "document_conversion", "/v1/documents/convert", "documents/convert")]
    [InlineData(GatewayEndpoint.SystemOne, "systemone", "/v1/systemone", "systemone")]
    [InlineData(GatewayEndpoint.Forecast, "forecast", "/v1/forecast", "forecast")]
    [InlineData(GatewayEndpoint.RealtimeGdm, "realtime_gdm", "/v1/realtime/gdm", "realtime")]
    public void Names_and_paths_are_the_documented_ones(GatewayEndpoint endpoint, string routingName, string clientPath, string? upstreamPath)
    {
        var info = GatewayEndpoints.Info(endpoint);
        info.RoutingName.ShouldBe(routingName);
        info.ClientPath.ShouldBe(clientPath);
        info.UpstreamPath.ShouldBe(upstreamPath);
    }

    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, ProviderCapabilities.ChatCompletions)]
    [InlineData(GatewayEndpoint.Embeddings, ProviderCapabilities.Embeddings)]
    [InlineData(GatewayEndpoint.Responses, ProviderCapabilities.Responses)]
    [InlineData(GatewayEndpoint.AnthropicMessages, ProviderCapabilities.AnthropicMessages)]
    [InlineData(GatewayEndpoint.AudioTranscriptions, ProviderCapabilities.AudioTranscriptions)]
    [InlineData(GatewayEndpoint.AudioTranslations, ProviderCapabilities.AudioTranslations)]
    [InlineData(GatewayEndpoint.Realtime, ProviderCapabilities.Realtime)]
    [InlineData(GatewayEndpoint.RealtimeTranslations, ProviderCapabilities.Realtime)]
    [InlineData(GatewayEndpoint.ImageGenerations, ProviderCapabilities.Images)]
    [InlineData(GatewayEndpoint.ImageEdits, ProviderCapabilities.Images)]
    [InlineData(GatewayEndpoint.Rerank, ProviderCapabilities.Rerank)]
    [InlineData(GatewayEndpoint.AudioSpeech, ProviderCapabilities.AudioSpeech)]
    [InlineData(GatewayEndpoint.DocumentConversion, ProviderCapabilities.DocumentConversion)]
    [InlineData(GatewayEndpoint.SystemOne, ProviderCapabilities.Decision)]
    [InlineData(GatewayEndpoint.Forecast, ProviderCapabilities.Forecast)]
    [InlineData(GatewayEndpoint.RealtimeGdm, ProviderCapabilities.VllmRealtime)]
    public void Provider_support_follows_the_required_capability(GatewayEndpoint endpoint, ProviderCapabilities capability)
    {
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Capabilities = capability }.Supports(endpoint).ShouldBeTrue();
        // OpenAI-compatible speech-to-text keeps the translations it had before the capabilities were split.
        var without = ~capability;
        if (endpoint == GatewayEndpoint.AudioTranslations) { without &= ~ProviderCapabilities.AudioTranscriptions; }
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Capabilities = without }.Supports(endpoint).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ProviderType.OpenAI)]
    [InlineData(ProviderType.AzureOpenAI)]
    [InlineData(ProviderType.AzureAIFoundry)]
    [InlineData(ProviderType.Anthropic)]
    [InlineData(ProviderType.Ollama)]
    [InlineData(ProviderType.OllamaCloud)]
    public void Rerank_is_optional_and_only_where_an_admin_turns_it_on(ProviderType type)
    {
        // OpenAI-compatible servers serve it only when the admin chose the Rerank capability; GDM serves it as part of its API.
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = type, Capabilities = (ProviderCapabilities)0x1FF }.Supports(GatewayEndpoint.Rerank).ShouldBeFalse();
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Capabilities = Providers.ProviderTypes.CompatibleDefault }
            .Supports(GatewayEndpoint.Rerank).ShouldBeFalse();
        new ProviderAccount { Name = "p", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm }.Supports(GatewayEndpoint.Rerank).ShouldBeTrue();
        GatewayEndpoints.Info(GatewayEndpoint.Rerank).Context.ShouldBe(ContextCheck.None);
    }

    [Fact]
    public void Gdm_serves_the_endpoints_of_its_documented_api_only()
    {
        var gdm = new ProviderAccount { Name = "gdm", BaseUrl = "https://ai.gdm.se/api/v1", Type = ProviderType.Gdm };

        gdm.Supports(GatewayEndpoint.ChatCompletions).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.Embeddings).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.ImageGenerations).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.ImageEdits).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.Rerank).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.AudioTranscriptions).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.AudioSpeech).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.DocumentConversion).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.SystemOne).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.Forecast).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.AudioTranslations).ShouldBeFalse(); // not documented by GDM
        gdm.Supports(GatewayEndpoint.Realtime).ShouldBeFalse(); // vLLM protocol, not OpenAI Realtime
        gdm.Supports(GatewayEndpoint.RealtimeGdm).ShouldBeTrue();
        gdm.Supports(GatewayEndpoint.AnthropicMessages).ShouldBeFalse();
    }

    [Fact]
    public void Models_endpoint_is_never_served_by_a_provider()
    {
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Capabilities = (ProviderCapabilities)0xFF }.Supports(GatewayEndpoint.Models).ShouldBeFalse();
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Capabilities = ProviderCapabilities.None }.Supports(GatewayEndpoint.Models).ShouldBeFalse();
    }

    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, new[] { ModelKind.Chat })]
    [InlineData(GatewayEndpoint.Responses, new[] { ModelKind.Chat })]
    [InlineData(GatewayEndpoint.AnthropicMessages, new[] { ModelKind.Chat })]
    [InlineData(GatewayEndpoint.Embeddings, new[] { ModelKind.Embedding })]
    [InlineData(GatewayEndpoint.AudioTranscriptions, new[] { ModelKind.Transcription })]
    [InlineData(GatewayEndpoint.AudioTranslations, new[] { ModelKind.Transcription })]
    [InlineData(GatewayEndpoint.Realtime, new[] { ModelKind.Realtime, ModelKind.Transcription })]
    [InlineData(GatewayEndpoint.RealtimeTranslations, new[] { ModelKind.SpeechTranslation })]
    [InlineData(GatewayEndpoint.ImageGenerations, new[] { ModelKind.Image })]
    [InlineData(GatewayEndpoint.ImageEdits, new[] { ModelKind.Image })]
    [InlineData(GatewayEndpoint.Rerank, new[] { ModelKind.Rerank })]
    [InlineData(GatewayEndpoint.AudioSpeech, new[] { ModelKind.SpeechSynthesis })]
    [InlineData(GatewayEndpoint.DocumentConversion, new[] { ModelKind.DocumentConversion })]
    [InlineData(GatewayEndpoint.SystemOne, new[] { ModelKind.Decision })]
    [InlineData(GatewayEndpoint.Forecast, new[] { ModelKind.Forecast })]
    [InlineData(GatewayEndpoint.RealtimeGdm, new[] { ModelKind.Realtime })]
    [InlineData(GatewayEndpoint.Models, new ModelKind[0])]
    public void Endpoints_serve_their_model_kinds(GatewayEndpoint endpoint, ModelKind[] kinds)
    {
        var info = GatewayEndpoints.Info(endpoint);
        foreach (var kind in Enum.GetValues<ModelKind>())
        {
            info.Serves(kind).ShouldBe(kinds.Contains(kind), $"{endpoint} / {kind}");
            GatewayEndpoints.ServingKind(kind).Contains(endpoint).ShouldBe(kinds.Contains(kind));
        }
    }

    [Fact]
    public void Flags_mark_audio_realtime_streaming_and_output()
    {
        GatewayEndpoints.All.Where(e => e.Format == RequestFormat.AudioUpload).Select(e => e.Endpoint).ShouldBe([GatewayEndpoint.AudioTranscriptions, GatewayEndpoint.AudioTranslations]);
        GatewayEndpoints.All.Where(e => e.IsRealtime).Select(e => e.Endpoint).ShouldBe([GatewayEndpoint.Realtime, GatewayEndpoint.RealtimeTranslations, GatewayEndpoint.RealtimeGdm]);
        GatewayEndpoints.All.Where(e => e.IsImage).Select(e => e.Endpoint).ShouldBe([GatewayEndpoint.ImageGenerations, GatewayEndpoint.ImageEdits]);
        GatewayEndpoints.All.Where(e => e.Format == RequestFormat.ImageUpload).Select(e => e.Endpoint).ShouldBe([GatewayEndpoint.ImageEdits]);
        GatewayEndpoints.All.Where(e => e.IsImage).ShouldAllBe(e => !e.SupportsStreaming && e.HasOutputTokens && e.Estimate == UsageEstimate.Pictures);
        GatewayEndpoints.Info(GatewayEndpoint.Embeddings).SupportsStreaming.ShouldBeFalse();
        GatewayEndpoints.Info(GatewayEndpoint.Embeddings).HasOutputTokens.ShouldBeFalse();
        GatewayEndpoints.Info(GatewayEndpoint.ChatCompletions).SupportsStreaming.ShouldBeTrue();
    }
}

public class ModelAllowListTests
{
    [Fact]
    public void Empty_allow_list_allows_every_model()
    {
        new VirtualKey { Name = "k", Prefix = "p", KeyHash = "h" }.IsModelAllowed("anything").ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Allow_list_is_case_insensitive_with_or_without_the_index(bool indexed)
    {
        var key = new VirtualKey { Name = "k", Prefix = "p", KeyHash = "h", AllowedModels = ["fors/Chat-Standard"] };
        if (indexed)
        {
            key.IndexAllowLists();
        }

        key.IsModelAllowed("FORS/chat-standard").ShouldBeTrue();
        key.IsModelAllowed("fors/chat-premium").ShouldBeFalse();
    }

    [Fact]
    public void Index_is_ignored_once_the_list_is_replaced_or_changed()
    {
        var key = new VirtualKey { Name = "k", Prefix = "p", KeyHash = "h", AllowedModels = ["a"] };
        key.IndexAllowLists();
        key.AllowedModels = ["b"];
        key.IsModelAllowed("b").ShouldBeTrue();
        key.IsModelAllowed("a").ShouldBeFalse();

        key.IndexAllowLists();
        key.AllowedModels.Add("c");
        key.IsModelAllowed("c").ShouldBeTrue();
    }
}

public class EligibilityTests
{
    private static ModelDeployment Deployment(ProviderCapabilities caps, bool enabled = true, bool drained = false, string name = "p")
    {
        var provider = new ProviderAccount { Name = name, BaseUrl = "http://x", Type = ProviderType.OpenAICompatible, Residency = DataResidency.Eu, Capabilities = caps, IsDrained = drained };
        return new ModelDeployment { Name = name + "/m", UpstreamModel = "m", IsEnabled = enabled, ProviderAccount = provider, ProviderAccountId = provider.Id };
    }

    [Fact]
    public void A_model_is_listable_when_some_endpoint_of_its_kind_is_supported()
    {
        var constraints = new RoutingConstraints(GatewayEndpoint.Models, null);
        RouteSelector.IsEligibleForAnyEndpoint(Deployment(ProviderCapabilities.Embeddings), ModelKind.Embedding, constraints).ShouldBeTrue();
        RouteSelector.IsEligibleForAnyEndpoint(Deployment(ProviderCapabilities.ChatCompletions), ModelKind.Embedding, constraints).ShouldBeFalse();
        RouteSelector.IsEligibleForAnyEndpoint(Deployment(ProviderCapabilities.Realtime), ModelKind.Transcription, constraints).ShouldBeTrue();
        RouteSelector.IsEligibleForAnyEndpoint(Deployment(ProviderCapabilities.Embeddings, drained: true), ModelKind.Embedding, constraints).ShouldBeFalse();
        RouteSelector.IsEligibleForAnyEndpoint(Deployment(ProviderCapabilities.Embeddings, enabled: false), ModelKind.Embedding, constraints).ShouldBeFalse();
    }

    [Fact]
    public void Deployment_eligibility_applies_availability_endpoint_and_allow_lists()
    {
        var chat = new RoutingConstraints(GatewayEndpoint.ChatCompletions, null);
        RouteSelector.IsEligible(Deployment(ProviderCapabilities.ChatCompletions), chat).ShouldBeTrue();
        RouteSelector.IsEligible(Deployment(ProviderCapabilities.ChatCompletions, drained: true), chat).ShouldBeFalse();
        RouteSelector.IsEligible(Deployment(ProviderCapabilities.Embeddings), chat).ShouldBeFalse();
        RouteSelector.IsEligible(Deployment(ProviderCapabilities.ChatCompletions, name: "other"), chat with { AllowedProviders = ["p"] }).ShouldBeFalse();
        RouteSelector.IsEligible(Deployment(ProviderCapabilities.ChatCompletions), chat with { AllowedResidencies = [DataResidency.OnPrem] }).ShouldBeFalse();
        RouteSelector.IsEligible((ModelDeployment?)null, chat).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ProviderType.OpenAI, GatewayEndpoint.Realtime, true)]
    [InlineData(ProviderType.AzureOpenAI, GatewayEndpoint.ImageGenerations, true)]
    [InlineData(ProviderType.AzureAIFoundry, GatewayEndpoint.Responses, true)]
    [InlineData(ProviderType.OpenAI, GatewayEndpoint.AnthropicMessages, false)]
    [InlineData(ProviderType.Anthropic, GatewayEndpoint.AnthropicMessages, true)]
    [InlineData(ProviderType.Anthropic, GatewayEndpoint.ChatCompletions, true)]
    [InlineData(ProviderType.Anthropic, GatewayEndpoint.Embeddings, false)]
    [InlineData(ProviderType.Ollama, GatewayEndpoint.Embeddings, true)]
    [InlineData(ProviderType.OllamaCloud, GatewayEndpoint.Embeddings, false)]
    public void Known_provider_types_serve_what_their_API_offers_whatever_is_stored(ProviderType type, GatewayEndpoint endpoint, bool supported)
    {
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = type, Capabilities = ProviderCapabilities.None }.Supports(endpoint).ShouldBe(supported);
        new ProviderAccount { Name = "p", BaseUrl = "http://x", Type = type, Capabilities = (ProviderCapabilities)0xFF }.Supports(endpoint).ShouldBe(supported);
    }

    [Fact]
    public void A_kind_of_model_can_be_called_for_what_its_endpoints_need()
    {
        GatewayEndpoints.CapabilitiesFor(ModelKind.Embedding).ShouldBe(ProviderCapabilities.Embeddings);
        GatewayEndpoints.CapabilitiesFor(ModelKind.Rerank).ShouldBe(ProviderCapabilities.Rerank);
        GatewayEndpoints.CapabilitiesFor(ModelKind.Chat).ShouldBe(
            ProviderCapabilities.ChatCompletions | ProviderCapabilities.Responses | ProviderCapabilities.AnthropicMessages | ProviderCapabilities.Streaming);
        foreach (var kind in Enum.GetValues<ModelKind>()) { GatewayEndpoints.CapabilitiesFor(kind).ShouldNotBe(ProviderCapabilities.None, kind.ToString()); }
    }
}

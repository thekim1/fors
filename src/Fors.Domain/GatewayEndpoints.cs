namespace Fors.Domain;

/// <summary>How a client sends its request to an endpoint.</summary>
public enum RequestFormat
{
    /// <summary>A GET without a body, answered by the gateway itself.</summary>
    None = 0,

    /// <summary>A JSON object.</summary>
    Json = 1,

    /// <summary>A multipart form with one audio file.</summary>
    AudioUpload = 2,

    /// <summary>A multipart form with the pictures to edit and an optional mask.</summary>
    ImageUpload = 3,

    /// <summary>A multipart form with the documents to convert.</summary>
    DocumentUpload = 4,

    /// <summary>A live WebSocket session.</summary>
    WebSocket = 5,
}

/// <summary>What the usage of a request is estimated from before the provider has answered.</summary>
public enum UsageEstimate
{
    /// <summary>The endpoint costs nothing.</summary>
    Nothing = 0,

    /// <summary>The size of the request, and the output tokens asked for.</summary>
    Tokens = 1,

    /// <summary>The playing time of the uploaded audio (<see cref="Usage.CostCalculator.EstimateTranscription"/>).</summary>
    AudioLength = 2,

    /// <summary>The length of the text to speak (<see cref="Usage.CostCalculator.EstimateSpeech"/>).</summary>
    SpeechLength = 3,

    /// <summary>The number and size of the pictures asked for (<see cref="Usage.CostCalculator.EstimateImages"/>).</summary>
    Pictures = 4,

    /// <summary>The administrator's page estimate: the page count is known only after the conversion (<c>Gateway:DocumentPageEstimate</c>).</summary>
    Pages = 5,

    /// <summary>The size of the request, and one output token per step of the forecast's horizon.</summary>
    ForecastSteps = 6,
}

/// <summary>What is compared with a model's context window before a request is sent.</summary>
public enum ContextCheck
{
    /// <summary>
    /// Nothing: audio, pictures and documents are not counted in tokens a context window limits, and a reranker scores each
    /// document against the query separately (providers split or truncate long ones), so the size of the request says nothing.
    /// </summary>
    None = 0,

    /// <summary>The whole request.</summary>
    WholeRequest = 1,

    /// <summary>
    /// The longest input: the body is a batch of independent inputs (embeddings) and the window limits each of them
    /// (<see cref="Usage.CostCalculator.EstimateLongestInputTokens"/>).
    /// </summary>
    LongestInput = 2,
}

/// <summary>
/// What a <see cref="GatewayEndpoint"/> is: its client path, the name routing conditions see, the provider path and
/// capability it needs, and the kinds of model it serves. One entry per enum value (see <see cref="GatewayEndpoints"/>).
/// </summary>
/// <param name="Endpoint">The endpoint this entry describes.</param>
/// <param name="RoutingName">The value of the <c>endpoint</c> variable in routing conditions.</param>
/// <param name="ClientPath">The path clients call, e.g. <c>/v1/chat/completions</c>.</param>
/// <param name="UpstreamPath">Path appended to a provider's base URL; null when the endpoint never reaches a provider.</param>
/// <param name="RequiredCapability">What a provider must support to serve the endpoint; <see cref="ProviderCapabilities.None"/> = no provider can.</param>
/// <param name="ModelKinds">The kinds of model the endpoint serves; none when it never reaches a provider.</param>
public sealed record GatewayEndpointInfo(
    GatewayEndpoint Endpoint,
    string RoutingName,
    string ClientPath,
    string? UpstreamPath,
    ProviderCapabilities RequiredCapability,
    params ModelKind[] ModelKinds)
{
    /// <summary>How the client sends its request.</summary>
    public RequestFormat Format { get; init; } = RequestFormat.Json;

    /// <summary>What a request is expected to use before the provider has answered: for the budget, and when no usage is reported.</summary>
    public UsageEstimate Estimate { get; init; } = UsageEstimate.Tokens;

    /// <summary>What is compared with a model's context window before sending.</summary>
    public ContextCheck Context { get; init; } = ContextCheck.WholeRequest;

    /// <summary>A client may ask for a streamed (SSE) answer.</summary>
    public bool SupportsStreaming { get; init; }

    /// <summary>The answer is billed for output tokens (embeddings are not).</summary>
    public bool HasOutputTokens { get; init; }

    /// <summary>A binary answer (audio/wav) rather than JSON; the provider's content type is passed through.</summary>
    public bool IsBinaryResponse { get; init; }

    /// <summary>Speaks the Anthropic protocol (request, answer and error shape) rather than OpenAI's.</summary>
    public bool IsAnthropic { get; init; }

    /// <summary>
    /// An answer without token counts is charged by the request-size estimate instead of nothing: rerankers that bill per
    /// search (Cohere's <c>meta.billed_units.search_units</c>, as on Azure AI Foundry) report no tokens, and
    /// neither do some OpenAI-compatible servers for embeddings. A document conversion without a page count is charged by the page estimate (<c>Gateway:DocumentPageEstimate</c>).
    /// </summary>
    public bool EstimatesUnreportedUsage { get; init; }

    /// <summary>A live WebSocket session.</summary>
    public bool IsRealtime => Format == RequestFormat.WebSocket;

    /// <summary>
    /// Costs nothing: no budget is reserved and the provider's token counts are not charged (token counting reports
    /// <c>input_tokens</c> it did not consume).
    /// </summary>
    public bool IsFree => Estimate == UsageEstimate.Nothing;

    /// <summary>The answer is billed per generated image (and per token for models that report tokens).</summary>
    public bool IsImage => Serves(ModelKind.Image);

    private readonly int _kindMask = ModelKinds.Aggregate(0, (mask, kind) => mask | (1 << (int)kind));

    /// <summary>Whether a model of <paramref name="kind"/> can be used with this endpoint.</summary>
    public bool Serves(ModelKind kind) => (_kindMask & (1 << (int)kind)) != 0;

    /// <summary>Whether a provider with <paramref name="capabilities"/> can serve this endpoint.</summary>
    public bool IsSupportedBy(ProviderCapabilities capabilities) =>
        RequiredCapability != ProviderCapabilities.None && (capabilities & RequiredCapability) == RequiredCapability;
}

/// <summary>The one table of endpoint semantics, indexed by enum value: lookups are an array access.</summary>
public static class GatewayEndpoints
{
    private static readonly GatewayEndpointInfo[] Table = Build(
    [
        new(GatewayEndpoint.ChatCompletions, "chat_completions", "/v1/chat/completions", "chat/completions", ProviderCapabilities.ChatCompletions, ModelKind.Chat)
            { SupportsStreaming = true, HasOutputTokens = true },
        new(GatewayEndpoint.Embeddings, "embeddings", "/v1/embeddings", "embeddings", ProviderCapabilities.Embeddings, ModelKind.Embedding)
            { Context = ContextCheck.LongestInput, EstimatesUnreportedUsage = true },
        new(GatewayEndpoint.Responses, "responses", "/v1/responses", "responses", ProviderCapabilities.Responses, ModelKind.Chat)
            { SupportsStreaming = true, HasOutputTokens = true },
        new(GatewayEndpoint.AnthropicMessages, "anthropic_messages", "/v1/messages", "messages", ProviderCapabilities.AnthropicMessages, ModelKind.Chat)
            { SupportsStreaming = true, HasOutputTokens = true, IsAnthropic = true },
        new(GatewayEndpoint.AnthropicCountTokens, "anthropic_count_tokens", "/v1/messages/count_tokens", "messages/count_tokens", ProviderCapabilities.AnthropicMessages, ModelKind.Chat)
            { Estimate = UsageEstimate.Nothing, IsAnthropic = true },
        new(GatewayEndpoint.Models, "models", "/v1/models", null, ProviderCapabilities.None)
            { Format = RequestFormat.None, Estimate = UsageEstimate.Nothing, Context = ContextCheck.None },
        new(GatewayEndpoint.AudioTranscriptions, "audio_transcriptions", "/v1/audio/transcriptions", "audio/transcriptions", ProviderCapabilities.AudioTranscriptions, ModelKind.Transcription)
            { Format = RequestFormat.AudioUpload, Estimate = UsageEstimate.AudioLength, Context = ContextCheck.None, SupportsStreaming = true, HasOutputTokens = true },
        new(GatewayEndpoint.AudioTranslations, "audio_translations", "/v1/audio/translations", "audio/translations", ProviderCapabilities.AudioTranslations, ModelKind.Transcription)
            { Format = RequestFormat.AudioUpload, Estimate = UsageEstimate.AudioLength, Context = ContextCheck.None, SupportsStreaming = true, HasOutputTokens = true },

        // Images answer in one piece: streaming (partial images) is not supported, the handler refuses `stream`.
        new(GatewayEndpoint.ImageGenerations, "image_generations", "/v1/images/generations", "images/generations", ProviderCapabilities.Images, ModelKind.Image)
            { Estimate = UsageEstimate.Pictures, Context = ContextCheck.None, HasOutputTokens = true },
        new(GatewayEndpoint.ImageEdits, "image_edits", "/v1/images/edits", "images/edits", ProviderCapabilities.Images, ModelKind.Image)
            { Format = RequestFormat.ImageUpload, Estimate = UsageEstimate.Pictures, Context = ContextCheck.None, HasOutputTokens = true },

        // Live transcription uses speech-to-text models on /v1/realtime.
        new(GatewayEndpoint.Realtime, "realtime", "/v1/realtime", "realtime", ProviderCapabilities.Realtime, ModelKind.Realtime, ModelKind.Transcription)
            { Format = RequestFormat.WebSocket, Context = ContextCheck.None, HasOutputTokens = true },
        // Reranking: Cohere-compatible JSON (query + documents in, index + relevance_score out), passed through unchanged.
        new(GatewayEndpoint.Rerank, "rerank", "/v1/rerank", "rerank", ProviderCapabilities.Rerank, ModelKind.Rerank)
            { Context = ContextCheck.None, EstimatesUnreportedUsage = true },
        new(GatewayEndpoint.RealtimeTranslations, "realtime_translations", "/v1/realtime/translations", "realtime/translations", ProviderCapabilities.Realtime, ModelKind.SpeechTranslation)
            { Format = RequestFormat.WebSocket, Context = ContextCheck.None, HasOutputTokens = true },
        new(GatewayEndpoint.AudioSpeech, "audio_speech", "/v1/audio/speech", "audio/speech", ProviderCapabilities.AudioSpeech, ModelKind.SpeechSynthesis)
            { Estimate = UsageEstimate.SpeechLength, Context = ContextCheck.None, IsBinaryResponse = true },
        new(GatewayEndpoint.DocumentConversion, "document_conversion", "/v1/documents/convert", "documents/convert", ProviderCapabilities.DocumentConversion, ModelKind.DocumentConversion)
            { Format = RequestFormat.DocumentUpload, Estimate = UsageEstimate.Pages, Context = ContextCheck.None, EstimatesUnreportedUsage = true },
        new(GatewayEndpoint.SystemOne, "systemone", "/v1/systemone", "systemone", ProviderCapabilities.Decision, ModelKind.Decision)
            { Context = ContextCheck.None },
        new(GatewayEndpoint.Forecast, "forecast", "/v1/forecast", "forecast", ProviderCapabilities.Forecast, ModelKind.Forecast)
            { Estimate = UsageEstimate.ForecastSteps, Context = ContextCheck.None, HasOutputTokens = true },
        new(GatewayEndpoint.RealtimeGdm, "realtime_gdm", "/v1/realtime/gdm", "realtime", ProviderCapabilities.VllmRealtime, ModelKind.Realtime)
            { Format = RequestFormat.WebSocket, Context = ContextCheck.None, HasOutputTokens = true },
        new(GatewayEndpoint.Context, "context", "/v1/fors/context", null, ProviderCapabilities.None)
            { Format = RequestFormat.None, Estimate = UsageEstimate.Nothing, Context = ContextCheck.None },
    ]);

    private static readonly GatewayEndpoint[][] ByKind = BuildByKind();

    /// <summary>Every endpoint, in enum order.</summary>
    public static IReadOnlyList<GatewayEndpointInfo> All => Table;

    public static GatewayEndpointInfo Info(GatewayEndpoint endpoint) =>
        (uint)endpoint < (uint)Table.Length ? Table[(int)endpoint] : throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, "Unknown gateway endpoint.");

    /// <summary>The endpoints a model of <paramref name="kind"/> can be used with.</summary>
    public static IReadOnlyList<GatewayEndpoint> ServingKind(ModelKind kind) =>
        (uint)kind < (uint)ByKind.Length ? ByKind[(int)kind] : [];

    /// <summary>What a model of <paramref name="kind"/> can be called for, if its provider supports it.</summary>
    public static ProviderCapabilities CapabilitiesFor(ModelKind kind) => ServingKind(kind).Select(Info).Aggregate(
        ProviderCapabilities.None, (all, e) => all | e.RequiredCapability | (e.SupportsStreaming ? ProviderCapabilities.Streaming : ProviderCapabilities.None));

    private static GatewayEndpointInfo[] Build(GatewayEndpointInfo[] entries)
    {
        var table = new GatewayEndpointInfo[entries.Max(e => (int)e.Endpoint) + 1];
        foreach (var entry in entries)
        {
            table[(int)entry.Endpoint] = entry;
        }

        return table;
    }

    private static GatewayEndpoint[][] BuildByKind()
    {
        var byKind = new GatewayEndpoint[Enum.GetValues<ModelKind>().Max(k => (int)k) + 1][];
        for (var kind = 0; kind < byKind.Length; kind++)
        {
            byKind[kind] = [.. Table.Where(e => e is not null && e.Serves((ModelKind)kind)).Select(e => e.Endpoint)];
        }

        return byKind;
    }
}

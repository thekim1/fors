namespace Fors.Domain;

/// <summary>Where a provider processes data. Drives PII routing and key residency restrictions.</summary>
public enum DataResidency
{
    /// <summary>Runs on the organisation's own infrastructure (e.g. Ollama, vLLM).</summary>
    OnPrem = 0,

    /// <summary>External provider contractually processing data inside the EU/EEA (e.g. Azure Sweden Central).</summary>
    Eu = 1,

    /// <summary>External provider that may process data outside the EU/EEA.</summary>
    External = 2,
}

public enum ProviderType
{
    OpenAI = 0,
    AzureOpenAI = 1,
    AzureAIFoundry = 2,
    Anthropic = 3,
    Ollama = 4,
    OllamaCloud = 5,
    OpenAICompatible = 6,

    /// <summary>GDM AI's OpenAI- and Anthropic-compatible inference API, with its own model catalogue.</summary>
    Gdm = 7,

    /// <summary>Google's Gemini API (Google AI Studio) through its OpenAI-compatible endpoint.</summary>
    Gemini = 8,

    /// <summary>
    /// Google Cloud's Vertex AI in one project and location: Gemini and open models through its OpenAI-compatible endpoint,
    /// Claude through Anthropic's format, embeddings through Google's own (<see cref="Providers.VertexEndpoint"/>).
    /// </summary>
    VertexAI = 9,

    /// <summary>
    /// Amazon Bedrock in one AWS region: Claude, OpenAI's and xAI's models in their own formats, other chat models through the
    /// Converse API, embeddings (<see cref="Providers.BedrockEndpoint"/>).
    /// </summary>
    AmazonBedrock = 10,
}

public enum ProviderAuthMode
{
    None = 0,

    /// <summary>Authorization: Bearer &lt;credential&gt;.</summary>
    Bearer = 1,

    /// <summary>api-key: &lt;credential&gt; (Azure OpenAI / Azure AI Foundry).</summary>
    ApiKeyHeader = 2,

    /// <summary>x-api-key: &lt;credential&gt; (Anthropic).</summary>
    XApiKeyHeader = 3,

    /// <summary>
    /// An AWS access key, <c>ACCESS_KEY_ID:SECRET_ACCESS_KEY[:SESSION_TOKEN]</c> (Amazon Bedrock): every request is signed with
    /// it (Signature Version 4), and the secret itself is never sent.
    /// </summary>
    AwsAccessKey = 4,

    /// <summary>
    /// A Google Cloud service account's JSON key (Vertex AI): the gateway signs an assertion with it, exchanges that for an
    /// access token that is valid for an hour, and sends the token as <c>Authorization: Bearer</c>.
    /// </summary>
    GoogleServiceAccount = 5,
}

[Flags]
public enum ProviderCapabilities
{
    None = 0,
    ChatCompletions = 1,
    Embeddings = 2,
    Responses = 4,
    AnthropicMessages = 8,
    Streaming = 16,

    /// <summary><c>/audio/transcriptions</c> and <c>/audio/translations</c> (speech to text).</summary>
    AudioTranscriptions = 32,

    /// <summary>Live audio over WebSocket: <c>/realtime</c> and <c>/realtime/translations</c> (OpenAI Realtime protocol).</summary>
    Realtime = 64,

    /// <summary><c>/images/generations</c> and <c>/images/edits</c> (text to image, image editing).</summary>
    Images = 128,

    /// <summary><c>/rerank</c>: Cohere-compatible document reranking (an OpenAI-compatible server that also serves it).</summary>
    Rerank = 256,

    /// <summary><c>/audio/translations</c> (speech to English text). Separate so a provider that only transcribes is not offered translations.</summary>
    AudioTranslations = 512,

    /// <summary><c>/audio/speech</c>: text to speech.</summary>
    AudioSpeech = 1024,

    /// <summary><c>/documents/convert</c>: documents to structured text.</summary>
    DocumentConversion = 2048,

    /// <summary><c>/systemone</c>: structured decisions.</summary>
    Decision = 4096,

    /// <summary><c>/forecast</c>: time-series forecasts.</summary>
    Forecast = 8192,

    /// <summary>Live transcription over WebSocket with the vLLM protocol (GDM), not OpenAI Realtime.</summary>
    VllmRealtime = 16384,
}

public enum ModelKind
{
    Chat = 0,
    Embedding = 1,

    /// <summary>Speech to text (Whisper, gpt-4o-transcribe, KB-Whisper …); used by the audio endpoints and live transcription.</summary>
    Transcription = 2,

    /// <summary>Realtime conversation models (gpt-realtime …) on <c>/v1/realtime</c>.</summary>
    Realtime = 3,

    /// <summary>Live speech translation models (gpt-realtime-translate …) on <c>/v1/realtime/translations</c>.</summary>
    SpeechTranslation = 4,

    /// <summary>Image generation and editing (gpt-image-1, DALL·E, FLUX …) on <c>/v1/images/generations</c> and <c>/v1/images/edits</c>.</summary>
    Image = 5,

    /// <summary>Rerankers (cross-encoders such as bge-reranker-v2-m3, Cohere Rerank) on <c>/v1/rerank</c>.</summary>
    Rerank = 6,

    /// <summary>Text to speech (GDM's sten-tts …) on <c>/v1/audio/speech</c>.</summary>
    SpeechSynthesis = 7,

    /// <summary>Document conversion (GDM's docling) on <c>/v1/documents/convert</c>.</summary>
    DocumentConversion = 8,

    /// <summary>Structured decisions (GDM's SystemOne models clef and laya) on <c>/v1/systemone</c>.</summary>
    Decision = 9,

    /// <summary>Time-series forecasts (GDM's timestral) on <c>/v1/forecast</c>.</summary>
    Forecast = 10,
}

/// <summary>
/// How request parameters must be adapted for a model family. Data-driven so new families
/// (e.g. GPT-6) are configuration, not code.
/// </summary>
public enum ParameterProfile
{
    /// <summary>Pass parameters through unchanged.</summary>
    Standard = 0,

    /// <summary>
    /// Reasoning-style OpenAI models (o-series, GPT-5/6 families): use <c>max_completion_tokens</c>
    /// instead of <c>max_tokens</c> and drop sampling parameters they reject.
    /// </summary>
    OpenAIReasoning = 1,
}

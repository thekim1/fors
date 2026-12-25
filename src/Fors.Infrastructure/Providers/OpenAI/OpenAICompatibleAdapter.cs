using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Providers.OpenAI;

/// <summary>
/// OpenAI-compatible providers: OpenAI, Azure OpenAI (v1 API), Azure AI Foundry, Ollama (/v1), Ollama Cloud,
/// vLLM and other compatible servers. Bodies pass through unchanged apart from the rewrites already applied. Also the base of the
/// adapters for platforms that serve some models through this API (Amazon Bedrock, Vertex AI, the Gemini API).
/// </summary>
public class OpenAICompatibleAdapter(ProviderHttpClient http) : ProviderAdapterBase(http)
{
    /// <summary>Deployments the provider told to use the Responses API for tool calls (<see cref="ResponsesBridge.IsHint"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _bridged = new();

    public override bool CanHandle(ProviderType type) =>
        type is not (ProviderType.Anthropic or ProviderType.AmazonBedrock or ProviderType.VertexAI or ProviderType.Gemini);

    /// <summary>Where an endpoint is called: the base URL and OpenAI's own path. Overridden for a platform that serves this API at another address.</summary>
    protected virtual Uri Address(ProviderCall call, GatewayEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(call);
        return ProviderTransport.BuildUri(call.Provider.BaseUrl, ProviderTransport.UpstreamPath(endpoint));
    }

    /// <summary>A client's own Responses request goes on without what a request policy added to it and the model does not take.</summary>
    protected override HttpContent Content(ProviderCall call, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Endpoint == GatewayEndpoint.Responses && ResponsesPolicyParameters.NotTaken(body, call) is { } notTaken
            ? new PooledJsonContent(body, notTaken, [])
            : base.Content(call, body);
    }

    public override async Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var endpoint = GatewayEndpoints.Info(call.Endpoint);
        if (endpoint.IsAnthropic)
        {
            return ProviderFailure.EndpointNotSupported;
        }

        if (endpoint.Format == RequestFormat.AudioUpload)
        {
            return await SendAudioAsync(call, cancellationToken);
        }

        if (endpoint.IsImage)
        {
            return await SendCompleteAsync(call, ReadImages, cancellationToken);
        }

        if (call.Endpoint == GatewayEndpoint.DocumentConversion)
        {
            return await SendCompleteAsync(call, ReadConversion, cancellationToken);
        }

        if (endpoint.IsBinaryResponse)
        {
            return await SendCompleteAsync(call, ReadBinary, cancellationToken);
        }

        var chat = call.Endpoint == GatewayEndpoint.ChatCompletions;
        if (chat && ResponsesBridge.Wants(call.Body) && (ResponsesBridge.IsKnownModel(call.Deployment) || _bridged.ContainsKey(call.Deployment.Id)))
        {
            return await SendThroughResponsesAsync(call, cancellationToken);
        }

        // The timeout covers the headers and a complete answer; a stream lives as long as the client is connected.
        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(Address(call, call.Endpoint), call.Body, call, timeout, cancellationToken);
        if (failure is not null)
        {
            // A deployment whose name did not tell us it needs the bridge: the provider says so. Remembered until restart.
            if (chat && ResponsesBridge.HasTools(call.Body) && ResponsesBridge.IsHint(failure))
            {
                _bridged.TryAdd(call.Deployment.Id, 0);
                return await SendThroughResponsesAsync(call, cancellationToken);
            }

            // A conversation that began with one of Google's models has its signatures in the tool calls, which mean nothing to another model and which
            // OpenAI refuses. Without them the request is as good, so it is sent again.
            if (chat && ToolCallSignatures.IsRefusal(failure))
            {
                using var changes = new TemporaryChanges();
                return ToolCallSignatures.Remove(call.Body, changes) ? await SendAsync(call, cancellationToken) : failure;
            }

            return failure;
        }

        if (!call.Stream)
        {
            using (response)
            {
                return await ReadJsonResultAsync(response!, call, timeout.Token, cancellationToken);
            }
        }

        var acc = new UsageAccumulator();
        return await OpenStreamAsync(response!, acc, evt => Transform(evt, acc, call.ClientRequestedStreamUsage), call, timeout, cancellationToken);
    }

    /// <summary>What the client gets for an event of a chat stream (see <see cref="TransformChunk"/>). Overridden for a provider whose events need more.</summary>
    protected virtual IEnumerable<SseEvent>? Transform(SseEvent evt, UsageAccumulator usage, bool clientWantsUsage) => TransformChunk(evt, usage, clientWantsUsage);

    /// <summary>
    /// A Chat Completions request sent as a Responses API request (see <see cref="ResponsesBridge"/>); the answer or
    /// stream comes back in Chat Completions form, so the client never sees the difference.
    /// </summary>
    private async Task<ProviderResult> SendThroughResponsesAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        JsonObject body;
        try
        {
            body = ResponsesBridge.ToResponsesRequest(call.Body);
        }
        catch (RequestTranslationException ex)
        {
            return Untranslatable(ex);
        }

        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(Address(call, GatewayEndpoint.Responses), body, call, timeout, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        if (call.Stream)
        {
            var acc = new UsageAccumulator();
            var translator = new ResponsesStreamTranslator(acc, call.ClientRequestedStreamUsage);
            return await OpenStreamAsync(response!, acc, translator.Translate, call, timeout, cancellationToken);
        }

        using (response)
        {
            var result = await ReadJsonResultAsync(response!, call, timeout.Token, cancellationToken);
            if (result is not ProviderJsonResult raw)
            {
                return result;
            }

            using (raw)
            {
                return JsonNode.Parse(raw.Body.Span) is JsonObject answer
                    ? new ProviderJsonResult(raw.StatusCode, JsonSerializer.SerializeToUtf8Bytes(ResponsesBridge.ToChatCompletion(answer), Compact), raw.Usage)
                    : new ProviderJsonResult(raw.StatusCode, raw.Body.ToArray(), raw.Usage);
            }
        }
    }

    /// <summary>
    /// Speech to text: the form fields and the file go upstream as <c>multipart/form-data</c>. The answer is JSON,
    /// plain text, SRT or WebVTT depending on <c>response_format</c>, or an SSE stream (gpt-4o-transcribe with
    /// <c>stream=true</c>; Whisper ignores <c>stream</c> and answers in one piece, which is passed on as such).
    /// </summary>
    private async Task<ProviderResult> SendAudioAsync(ProviderCall call, CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeout(call, cancellationToken);
        var (response, failure) = await SendRawAsync(Address(call, call.Endpoint), Form(call.Body, call.Upload!), call, timeout, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        if (call.Stream && response!.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            var acc = new UsageAccumulator();
            return await OpenStreamAsync(response, acc, evt => TransformChunk(evt, acc, clientWantsUsage: true), call, timeout, cancellationToken);
        }

        using (response)
        {
            return await ReadCompleteAsync(response!, call, call.Upload!.Files[0], static (response, buffer, length, audio) =>
            {
                var contentType = response.Content.Headers.ContentType;
                var json = contentType?.MediaType is null or "application/json" || contentType.MediaType.EndsWith("+json", StringComparison.Ordinal);
                var (usage, reported) = json ? ProviderJson.ReadTranscriptionUsage(buffer.AsSpan(0, length)) : default;

                // What the provider did not report is estimated: audio length from the file, transcript from the answer.
                var estimate = CostCalculator.EstimateTranscription(AudioDuration.Estimate(audio.Data.Span));
                usage = reported
                    ? usage with { AudioSeconds = usage.AudioSeconds > 0 ? usage.AudioSeconds : estimate.AudioSeconds }
                    : estimate with { OutputTokens = CostCalculator.EstimateTokens(length) };
                return new ProviderJsonResult((int)response.StatusCode, buffer.AsMemory(0, length), usage, buffer, json ? null : contentType!.ToString());
            }, timeout.Token, cancellationToken);
        }
    }

    /// <summary>
    /// A request with one complete answer that is not chat: a JSON body, or for an upload the form fields and files as
    /// <c>multipart/form-data</c>. <paramref name="read"/> builds the result and reads the usage.
    /// </summary>
    private async Task<ProviderResult> SendCompleteAsync(ProviderCall call, Func<HttpResponseMessage, byte[], int, JsonObject, ProviderResult> read, CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeout(call, cancellationToken);
        var uri = Address(call, call.Endpoint);
        var (response, failure) = call.Upload is { } upload
            ? await SendRawAsync(uri, Form(call.Body, upload), call, timeout, cancellationToken)
            : await SendRawAsync(uri, call.Body, call, timeout, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        using (response)
        {
            return await ReadCompleteAsync(response!, call, call.Body, read, timeout.Token, cancellationToken);
        }
    }

    /// <summary>
    /// The answer to image generation and editing, passed on as received: <c>data[]</c> holds base64 pictures or URLs, and
    /// token-billed models (gpt-image-1) report <c>usage</c>. Streaming (<c>partial_images</c>) is refused before the call, so it
    /// is never asked for.
    /// </summary>
    private static ProviderJsonResult ReadImages(HttpResponseMessage response, byte[] buffer, int length, JsonObject body) =>
        new((int)response.StatusCode, buffer.AsMemory(0, length), ProviderJson.ReadImageUsage(buffer.AsSpan(0, length), body), buffer);

    /// <summary>The answer to a document conversion: JSON, passed on as received, with <c>usage.pages</c> for billing.</summary>
    private static ProviderJsonResult ReadConversion(HttpResponseMessage response, byte[] buffer, int length, JsonObject body) =>
        new((int)response.StatusCode, buffer.AsMemory(0, length), ProviderJson.ReadUsage(buffer.AsSpan(0, length)), buffer);

    /// <summary>Response headers of <c>audio/speech</c> that clients need (the duration is also what billing uses).</summary>
    private static readonly string[] SpeechResponseHeaders =
        ["X-Audio-Duration-Seconds", "X-Audio-Original-Duration-Seconds", "X-Audio-Trimmed-Seconds"];

    /// <summary>
    /// A complete binary answer, such as text to speech. The bytes are passed through with the provider's content type;
    /// the duration comes from <c>X-Audio-Duration-Seconds</c>, or the WAV header when that header is absent.
    /// </summary>
    private static ProviderJsonResult ReadBinary(HttpResponseMessage response, byte[] buffer, int length, JsonObject body)
    {
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        var seconds = Header(response, "X-Audio-Duration-Seconds") is { } text &&
                      decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0
            ? parsed
            : AudioDuration.Estimate(buffer.AsSpan(0, length));
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in SpeechResponseHeaders)
        {
            if (TryHeader(response, name, out var value))
            {
                headers[name] = value;
            }
        }

        return new ProviderJsonResult((int)response.StatusCode, buffer.AsMemory(0, length),
            new TokenUsage(0, 0, 0, seconds), buffer, contentType, headers);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        TryHeader(response, name, out var value) ? value : null;

    private static bool TryHeader(HttpResponseMessage response, string name, out string value)
    {
        if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
        {
            value = values.FirstOrDefault() ?? string.Empty;
            return value.Length > 0;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>An upload as it goes upstream: the form fields, then the files, each in the field it came in.</summary>
    private static MultipartFormDataContent Form(JsonObject fields, UploadedFiles upload)
    {
        var form = FormFields(fields);
        foreach (var file in upload.Files)
        {
            var content = new ReadOnlyMemoryContent(file.Data);
            content.Headers.ContentType = MediaTypeHeaderValue.TryParse(file.ContentType, out var type) ? type : new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, file.Field, file.FileName);
        }

        return form;
    }

    private static MultipartFormDataContent FormFields(JsonObject fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, node) in fields)
        {
            // Repeated fields (timestamp_granularities[], include[]) were collected into an array.
            var values = node is JsonArray array ? (IEnumerable<JsonNode?>)array : [node];
            foreach (var value in values)
            {
                if (value is JsonValue v)
                {
                    var part = new StringContent(v.TryGetValue<string>(out var s) ? s : v.TryGetValue<bool>(out var b) ? (b ? "true" : "false") : v.ToJsonString());
                    part.Headers.ContentType = null; // plain form field, as clients send it
                    form.Add(part, name);
                }
            }
        }

        return form;
    }

    /// <summary>
    /// Reads the usage and the text length of a chunk. Null passes it on as it is (see <see cref="ProviderAdapterBase.OpenStreamAsync"/>);
    /// a usage chunk that only the gateway asked for becomes nothing.
    /// </summary>
    internal static IEnumerable<SseEvent>? TransformChunk(SseEvent evt, UsageAccumulator acc, bool clientWantsUsage)
    {
        if (evt.IsDone)
        {
            return null;
        }

        // Fast path for the content chunks that make up nearly the whole stream: only the text length is needed.
        // Real OpenAI/Azure chunks carry "usage":null, which counts as no usage.
        if (!ProviderJson.HasUsageValue(evt.Utf8.Span))
        {
            acc.OutputCharacters += ProviderJson.OpenAIContentLength(evt.Utf8.Span);
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(evt.Utf8.Span);
        }
        catch (JsonException)
        {
            node = null;
        }

        if (node is JsonObject obj)
        {
            // Chat completions chunk
            if (obj["usage"] is JsonObject && UsageParser.TryRead(obj["usage"], out var usage))
            {
                UsageParser.Apply(acc, usage);
                if (!clientWantsUsage && obj["choices"] is JsonArray { Count: 0 })
                {
                    // Usage-only chunk injected by the gateway; the client did not ask for it.
                    return [];
                }
            }

            // Responses API: usage arrives in response.completed
            if (obj["response"]?["usage"] is JsonObject responseUsage && UsageParser.TryRead(responseUsage, out var ru))
            {
                UsageParser.Apply(acc, ru);
            }

            if (obj["choices"] is JsonArray choices)
            {
                foreach (var choice in choices)
                {
                    if (choice?["delta"]?["content"] is JsonValue content && content.TryGetValue<string>(out var text))
                    {
                        acc.OutputCharacters += text.Length;
                    }
                }
            }
            else if (obj["delta"] is JsonValue delta && delta.TryGetValue<string>(out var responseDelta))
            {
                acc.OutputCharacters += responseDelta.Length;
            }
        }

        return null;
    }
}

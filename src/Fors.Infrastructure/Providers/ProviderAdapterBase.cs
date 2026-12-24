using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// What every provider adapter shares: sending a request (provider timeouts and connection errors become transient
/// failures), reading a complete answer without building a document tree, and reading an SSE stream.
/// </summary>
public abstract class ProviderAdapterBase(ProviderHttpClient http) : IProviderAdapter
{
    protected static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    /// <summary>An error body beyond this is not read: the status says enough.</summary>
    private const int MaxErrorBytes = 1024 * 1024;

    public abstract bool CanHandle(ProviderType type);

    public abstract Task<ProviderResult> SendAsync(ProviderCall call, CancellationToken cancellationToken);

    /// <summary>
    /// Sends the request and returns either the (successful) response with headers read, or a failure.
    /// Caller cancellation propagates as <see cref="OperationCanceledException"/>; provider timeouts become a
    /// transient 504 failure.
    /// </summary>
    protected Task<(HttpResponseMessage? Response, ProviderFailure? Failure)> SendRawAsync(
        Uri uri, JsonObject body, ProviderCall call, CancellationTokenSource timeout, CancellationToken cancellationToken) =>
        SendRawAsync(uri, new PooledJsonContent(body), call, timeout, cancellationToken);

    /// <summary>As above with any request content (the multipart upload of the audio endpoints). The content is disposed.</summary>
    protected async Task<(HttpResponseMessage? Response, ProviderFailure? Failure)> SendRawAsync(
        Uri uri, HttpContent content, ProviderCall call, CancellationTokenSource timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeout);
        ArgumentNullException.ThrowIfNull(call);
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        if (!http.Permits(uri))
        {
            return (null, ProviderFailure.HttpsRequired);
        }

        if (call.Stream)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        }

        ProviderAuth.Apply(request, call.Provider, call.Credential);

        HttpResponseMessage response;
        try
        {
            response = await (call.Stream ? http.StreamClient : http.Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, ProviderFailure.Timeout);
        }
        catch (HttpRequestException ex)
        {
            return (null, new ProviderFailure(502, ProviderFailureCause.ConnectionFailed, $"connection_error:{ex.HttpRequestError}"));
        }

        if (response.IsSuccessStatusCode)
        {
            return (response, null);
        }

        using (response)
        {
            string? errorBody = null;
            try
            {
                await response.Content.LoadIntoBufferAsync(MaxErrorBytes, timeout.Token);
                errorBody = await response.Content.ReadAsStringAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (IsBrokenBody(ex) || ex is InvalidOperationException) // the last: an unknown charset
            {
                // The status decides what happens next; only the provider's message is lost.
            }

            var status = (int)response.StatusCode;
            return (null, ProviderFailure.FromStatus(status, errorBody, response.Content.Headers.ContentType?.ToString(),
                ProviderTransport.RetryAfter(response, http.Time.GetUtcNow())));
        }
    }

    /// <summary>
    /// Reads a complete JSON answer and its token usage without building a document tree: the bytes are passed to
    /// the client as received. Returns a failure as <see cref="ReadCompleteAsync"/> does.
    /// </summary>
    protected static Task<ProviderResult> ReadJsonResultAsync(HttpResponseMessage response, ProviderCall call, CancellationToken timeout, CancellationToken cancellationToken) =>
        ReadCompleteAsync(response, call, 0,
            static (response, buffer, length, _) => new ProviderJsonResult((int)response.StatusCode, buffer.AsMemory(0, length), ProviderJson.ReadUsage(buffer.AsSpan(0, length)), buffer),
            timeout, cancellationToken);

    /// <summary>
    /// Reads a complete answer into a pooled buffer and hands it to <paramref name="read"/>, which builds the result that
    /// owns the buffer (and reads the usage). Nothing has been sent to the client, so whatever goes wrong is a failure another provider can make
    /// up for: a timeout, a connection that breaks, an answer that is too large (<see cref="ProviderCall.MaxAnswerBytes"/>); a
    /// <see cref="JsonException"/> from <paramref name="read"/> returns the buffer and becomes <see cref="ProviderFailure.InvalidJson"/>.
    /// <paramref name="state"/> keeps <paramref name="read"/> a static lambda, so the hot path allocates no closure.
    /// </summary>
    protected static async Task<ProviderResult> ReadCompleteAsync<TState>(HttpResponseMessage response, ProviderCall call, TState state,
        Func<HttpResponseMessage, byte[], int, TState, ProviderResult> read, CancellationToken timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(read);
        byte[] buffer;
        int length;
        try
        {
            if (await ProviderJson.ReadBodyAsync(response.Content, call.MaxAnswerBytes, timeout) is not { } body)
            {
                return ProviderFailure.AnswerTooLarge;
            }

            (buffer, length) = body;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderFailure.Timeout;
        }
        catch (Exception ex) when (IsBrokenBody(ex))
        {
            return ex is InvalidDataException ? ProviderFailure.InvalidEncoding : ProviderFailure.AnswerBroken;
        }

        try
        {
            return read(response, buffer, length, state);
        }
        catch (JsonException)
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            return ProviderFailure.InvalidJson;
        }
    }

    /// <summary>What reading a body throws when the connection breaks, or when the body cannot be decompressed.</summary>
    private static bool IsBrokenBody(Exception ex) => ex is IOException or HttpRequestException or InvalidDataException;

    protected static CancellationTokenSource CreateTimeout(ProviderCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var limit = ProviderTransport.RequestTimeout(call.Provider);
        cts.CancelAfter(call.StreamStartTimeout > TimeSpan.Zero && call.StreamStartTimeout < limit ? call.StreamStartTimeout : limit);
        return cts;
    }

    /// <summary>
    /// Waits for the stream's first event, so a provider that fails at once can still be replaced by the next one: an error
    /// event is the same failure as that error's HTTP status, a stream without events is an invalid answer. Nothing has been
    /// sent to the client yet. A later error event sets <see cref="UsageAccumulator.ProviderFailed"/> and is passed on.
    /// Takes over <paramref name="response"/>. With <see cref="ProviderCall.StreamStartTimeout"/>, <paramref name="timeout"/>
    /// (which began with the request) also ends the wait for the first event. With <see cref="ProviderCall.StreamIdleTimeout"/>, a provider that goes
    /// silent ends the stream: before the first event as a timeout, later as a <see cref="StreamIdleException"/>.
    /// <paramref name="transform"/> gives the events the client gets for one of the provider's, or null to pass it on as it is
    /// (nearly every event: nothing is allocated for it). An event is valid until the next one is read (<see cref="SseEvent"/>).
    /// </summary>
    protected static async Task<ProviderResult> OpenStreamAsync(HttpResponseMessage response, UsageAccumulator usage, Func<SseEvent, IEnumerable<SseEvent>?> transform,
        ProviderCall call, CancellationTokenSource timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(transform);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(timeout);

        // Without a limit the client's token is used as it is. With one, the stream has to outlive the timeout's token.
        var starts = call.StreamStartTimeout > TimeSpan.Zero;
        var limited = starts || call.StreamIdleTimeout > TimeSpan.Zero ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : null;
        var idle = call.StreamIdleTimeout > TimeSpan.Zero ? new StreamIdleWatch(call.StreamIdleTimeout, limited!) : null;
        var link = !starts ? default : timeout.Token.UnsafeRegister(static source => ((CancellationTokenSource)source!).Cancel(), limited);
        var token = limited?.Token ?? cancellationToken;
        IAsyncEnumerator<SseEvent>? events = null;
        var opened = false;
        try
        {
            ProviderFailure? failure;
            try
            {
                var stream = Decoded(await response.Content.ReadAsStreamAsync(token), response.Content.Headers.ContentEncoding);
                events = SseReader.ReadAsync(stream, token, idle).GetAsyncEnumerator(CancellationToken.None);
                failure = await events.MoveNextAsync() ? StreamErrors.Read(events.Current) : ProviderFailure.EmptyStream;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failure = ProviderFailure.Timeout;
            }
            catch (Exception ex) when (IsBrokenBody(ex))
            {
                failure = new ProviderFailure(502, ProviderFailureCause.ConnectionFailed, "connection_error:stream");
            }

            await link.DisposeAsync(); // from here the stream lives as long as the client is connected
            if (failure is null && limited is { IsCancellationRequested: true } && !cancellationToken.IsCancellationRequested)
            {
                failure = ProviderFailure.Timeout; // the time ran out just as the first event arrived
            }

            if (failure is not null)
            {
                return failure;
            }

            opened = true;
            return new ProviderStreamResult(Relay(events!, usage, transform, limited, idle), usage, response);
        }
        finally
        {
            if (!opened)
            {
                await link.DisposeAsync();
                if (events is not null)
                {
                    await events.DisposeAsync();
                }

                idle?.Dispose();
                limited?.Dispose();
                response.Dispose();
            }
        }
    }

    /// <summary>The events from the current one (already read and checked) to the end.</summary>
    private static async IAsyncEnumerable<SseEvent> Relay(IAsyncEnumerator<SseEvent> events, UsageAccumulator usage, Func<SseEvent, IEnumerable<SseEvent>?> transform,
        CancellationTokenSource? limited, StreamIdleWatch? idle)
    {
        try
        {
            do
            {
                var outputs = transform(events.Current);
                if (outputs is null)
                {
                    yield return events.Current;
                }
                else
                {
                    foreach (var output in outputs)
                    {
                        yield return output;
                    }
                }

                bool more;
                try
                {
                    more = await events.MoveNextAsync();
                }
                catch (OperationCanceledException) when (idle is { Expired: true })
                {
                    throw new StreamIdleException();
                }

                if (!more)
                {
                    yield break;
                }

                if (StreamErrors.Read(events.Current) is not null)
                {
                    usage.ProviderFailed = true;
                }
            }
            while (true);
        }
        finally
        {
            await events.DisposeAsync(); // closes the stream too
            idle?.Dispose();
            limited?.Dispose();
        }
    }

    /// <summary>
    /// The stream client asks for no compression, but an upstream may compress anyway: decode it here rather than hand
    /// compressed bytes to the SSE reader.
    /// </summary>
    internal static Stream Decoded(Stream stream, ICollection<string> contentEncoding) =>
        contentEncoding.Count == 0 ? stream : contentEncoding.Last().ToLowerInvariant() switch
        {
            "gzip" => new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress),
            "br" => new System.IO.Compression.BrotliStream(stream, System.IO.Compression.CompressionMode.Decompress),
            "deflate" => new System.IO.Compression.ZLibStream(stream, System.IO.Compression.CompressionMode.Decompress),
            _ => stream,
        };

    protected static string Serialize(JsonNode node) => node.ToJsonString(Compact);

    /// <summary>
    /// The client's request cannot be translated for the provider: 400 without a call. Not a failure of the provider, and another
    /// target of the alias may be able to take it, unless the request is wrong in itself.
    /// </summary>
    protected static ProviderFailure Untranslatable(RequestTranslationException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var error = new JsonObject
        {
            ["error"] = new JsonObject { ["message"] = ex.Message, ["type"] = "invalid_request_error", ["code"] = ex.Code, ["param"] = ex.Param },
        };
        return new ProviderFailure(400, ProviderFailureCause.RequestRejected, ex.Code, error.ToJsonString(), "application/json") { AnotherMayAccept = !ex.IsInvalid };
    }
}

using System.Buffers;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Infrastructure.Providers;

public abstract class ProviderResult(IReadOnlyDictionary<string, string>? responseHeaders = null)
{
    /// <summary>Provider headers the gateway passes on (for example speech's <c>X-Audio-Duration-Seconds</c>, or Anthropic's rate limits).</summary>
    public IReadOnlyDictionary<string, string>? ResponseHeaders { get; init; } = responseHeaders;
}

/// <summary>Why a provider attempt failed, which decides what the gateway does next (see <see cref="ProviderFailure"/>).</summary>
public enum FailureKind
{
    /// <summary>Overloaded, unreachable, timed out or answered garbage: try the next provider and count it against the circuit breaker.</summary>
    Transient = 0,

    /// <summary>Our configuration or account is wrong (credential, credit, access, model name, plain HTTP in production): try the next provider.</summary>
    ProviderConfig = 1,

    /// <summary>The client's request is the problem (e.g. an invalid parameter): answer it, another provider would refuse it too.</summary>
    ClientError = 2,

    /// <summary>The provider type cannot serve this endpoint, or this request: try the next provider.</summary>
    Unsupported = 3,
}

/// <summary>
/// Upstream failed before any byte was sent to the client. <see cref="Cause"/> says why; its <see cref="Kind"/> decides
/// fallback and circuit breaking.
/// </summary>
public sealed class ProviderFailure(int statusCode, ProviderFailureCause cause, string reason, string? body = null, string? contentType = null, TimeSpan? retryAfter = null) : ProviderResult
{
    /// <summary>Production refuses to send content or credentials over plain HTTP.</summary>
    public static ProviderFailure HttpsRequired { get; } = new(503, ProviderFailureCause.Misconfigured, "https_required");

    /// <summary>The provider's address is one that must not be called (<see cref="ProviderAddressPolicy"/>). Nothing was sent.</summary>
    public static ProviderFailure AddressNotAllowed { get; } = new(503, ProviderFailureCause.Misconfigured, "provider_address_not_allowed");

    /// <summary>The stored credential cannot be decrypted (Data Protection key ring missing?).</summary>
    public static ProviderFailure CredentialUnavailable { get; } = new(500, ProviderFailureCause.Misconfigured, "credential_unavailable");

    /// <summary>There is no credential, or it is not what the provider's authentication needs (an AWS access key, a Google service account's key).</summary>
    public static ProviderFailure CredentialInvalid { get; } = new(500, ProviderFailureCause.Misconfigured, "credential_invalid");

    public static ProviderFailure EndpointNotSupported { get; } = new(400, ProviderFailureCause.EndpointNotSupported, "endpoint_not_supported");

    public static ProviderFailure Timeout { get; } = new(504, ProviderFailureCause.Timeout, "timeout");

    /// <summary>The connection broke while the answer was read. The provider may have done, and bill, the whole work.</summary>
    public static ProviderFailure AnswerBroken { get; } = new(502, ProviderFailureCause.ConnectionFailed, "connection_error:answer");

    /// <summary>A complete answer larger than <see cref="ProviderCall.MaxAnswerBytes"/>.</summary>
    public static ProviderFailure AnswerTooLarge { get; } = new(502, ProviderFailureCause.InvalidAnswer, "answer_too_large");

    /// <summary>An answer that cannot be decompressed.</summary>
    public static ProviderFailure InvalidEncoding { get; } = new(502, ProviderFailureCause.InvalidAnswer, "invalid_encoding");

    public static ProviderFailure InvalidJson { get; } = new(502, ProviderFailureCause.InvalidAnswer, "invalid_json");

    /// <summary>A stream that ended before its first event (or an answer that is not a stream at all).</summary>
    public static ProviderFailure EmptyStream { get; } = new(502, ProviderFailureCause.InvalidAnswer, "empty_stream");

    public int StatusCode { get; } = statusCode;
    public ProviderFailureCause Cause { get; } = cause;

    /// <summary>
    /// The request was not sent, because it has something this provider cannot take: the next target of the alias may be able to. When there is
    /// none, the client gets <see cref="Body"/>.
    /// </summary>
    public bool AnotherMayAccept { get; init; }

    public FailureKind Kind => AnotherMayAccept ? FailureKind.Unsupported : Cause switch
    {
        ProviderFailureCause.CredentialRejected or ProviderFailureCause.OutOfCredit or ProviderFailureCause.AccessDenied
            or ProviderFailureCause.ModelNotFound or ProviderFailureCause.Misconfigured => FailureKind.ProviderConfig,
        ProviderFailureCause.EndpointNotSupported => FailureKind.Unsupported,
        ProviderFailureCause.RequestRejected => FailureKind.ClientError,
        _ => FailureKind.Transient,
    };

    public string Reason { get; } = reason;
    public string? Body { get; } = body;
    public string? ContentType { get; } = contentType;

    /// <summary>How long the provider asked us to wait (<c>Retry-After</c>, <c>retry-after-ms</c>); null when it did not say.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>Everything but a client error is worth another provider.</summary>
    public bool CanFallBack => Kind != FailureKind.ClientError;

    /// <summary>
    /// A quick, passing failure worth one more try on the same deployment: a connection error or 502/503/504 without
    /// <c>Retry-After</c>. Not a timeout (the attempt already took the whole timeout and may still be generating), not
    /// a 429 or a <c>Retry-After</c> (a quota: the deployment is put on cooldown instead).
    /// </summary>
    public bool IsRetryable => Kind == FailureKind.Transient && RetryAfter is null
        && (Reason.StartsWith("connection_error", StringComparison.Ordinal) || StatusCode is 502 or 503 && Reason.StartsWith("http_", StringComparison.Ordinal) || Reason == "http_504");

    /// <summary>Only transient failures say something about the provider's health.</summary>
    public bool CountsAgainstCircuit => Kind == FailureKind.Transient;

    /// <summary>
    /// The whole provider is unusable until someone acts (a new credential, more credit), whatever the model: worth pausing.
    /// </summary>
    public bool PausesProvider => Cause is ProviderFailureCause.CredentialRejected or ProviderFailureCause.OutOfCredit;

    /// <summary>
    /// The same request may succeed later without anyone changing anything. Not so for a rejected credential, an account without credit or a wrong
    /// configuration, nor when the provider itself said <c>x-should-retry: false</c>.
    /// </summary>
    public bool MayPass => Kind == FailureKind.Transient
        && !(ResponseHeaders?.TryGetValue(AnthropicProtocol.ShouldRetryHeader, out var retry) == true && retry == AnthropicProtocol.ShouldRetry(false));

    /// <summary>The same failure with another error body (translated to the client API's shape).</summary>
    public ProviderFailure WithBody(string body, string contentType) => new(StatusCode, Cause, Reason, body, contentType, RetryAfter) { AnotherMayAccept = AnotherMayAccept, ResponseHeaders = ResponseHeaders };

    /// <summary>The same failure with the headers of the provider's answer that the client gets.</summary>
    public ProviderFailure WithHeaders(IReadOnlyDictionary<string, string>? headers) =>
        headers is null ? this : new(StatusCode, Cause, Reason, Body, ContentType, RetryAfter) { AnotherMayAccept = AnotherMayAccept, ResponseHeaders = headers };

    /// <summary>A failure for an upstream HTTP error status, with the provider's error body when there is one.</summary>
    public static ProviderFailure FromStatus(int status, string? body = null, string? contentType = null, TimeSpan? retryAfter = null)
    {
        var cause = ProviderFailureCauses.Of(status, body);
        // "http_400" alone would look like the client's mistake.
        return new(status, cause, cause == ProviderFailureCause.OutOfCredit ? "out_of_credit" : $"http_{status}", body, contentType, retryAfter);
    }
}

/// <summary>
/// A complete JSON answer, held as the UTF-8 bytes to send to the client so it is never re-serialised. When
/// <c>pooled</c> is given, <see cref="Body"/> lives in that rented array and <see cref="Dispose"/> returns it.
/// Transcriptions may also be plain text, SRT or WebVTT; <see cref="ContentType"/> is then the provider's.
/// </summary>
public sealed class ProviderJsonResult(int statusCode, ReadOnlyMemory<byte> body, TokenUsage usage, byte[]? pooled = null, string? contentType = null,
        IReadOnlyDictionary<string, string>? responseHeaders = null) : ProviderResult(responseHeaders), IDisposable
{
    private byte[]? _pooled = pooled;

    public int StatusCode { get; } = statusCode;
    public ReadOnlyMemory<byte> Body { get; } = body;
    public TokenUsage Usage { get; } = usage;

    /// <summary>Null means <c>application/json</c>.</summary>
    public string? ContentType { get; } = contentType;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pooled, null) is { } buffer)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>Streaming response. Usage is populated while <see cref="Events"/> is enumerated.</summary>
public sealed class ProviderStreamResult(IAsyncEnumerable<SseEvent> events, UsageAccumulator usage, IDisposable? owner) : ProviderResult, IDisposable
{
    public IAsyncEnumerable<SseEvent> Events { get; } = events;
    public UsageAccumulator Usage { get; } = usage;

    public void Dispose() => owner?.Dispose();
}

using Fors.Infrastructure.Providers.Amazon;

namespace Fors.Infrastructure.Providers;

/// <summary>Reads the events of a provider's stream, which it closes at the end. An event is valid until the next one is read, and at most <paramref name="maxEventBytes"/> long.</summary>
public delegate IAsyncEnumerable<SseEvent> StreamEventReader(Stream stream, CancellationToken cancellationToken, StreamIdleWatch? idle, int maxEventBytes);

/// <summary>How a provider sends a stream: what the request's <c>Accept</c> header asks for, and how the events are read.</summary>
/// <param name="Accept">Null for an API that takes no <c>Accept</c> header for a stream.</param>
public sealed record StreamFormat(string? Accept, StreamEventReader Read)
{
    /// <summary>Server-sent events, as nearly every provider sends them.</summary>
    public static StreamFormat ServerSentEvents { get; } = new("text/event-stream", SseReader.ReadAsync);

    /// <summary>AWS's binary event stream, each event named by its type (Amazon Bedrock's ConverseStream).</summary>
    public static StreamFormat AwsEvents { get; } = new(null, (stream, ct, idle, _) => AwsEventReader.ReadAsync(stream, ct, idle));

    /// <summary>AWS's binary event stream with the model's own events packed inside (Amazon Bedrock's InvokeModelWithResponseStream).</summary>
    public static StreamFormat AwsModelEvents { get; } = new(null, (stream, ct, idle, _) => AwsEventReader.ReadModelEventsAsync(stream, ct, idle));
}

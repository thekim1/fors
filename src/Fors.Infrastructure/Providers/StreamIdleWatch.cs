namespace Fors.Infrastructure.Providers;

/// <summary>
/// Cancels a stream when its provider has sent nothing, not even a keep-alive comment, for <c>limit</c>. Only the time spent waiting for the
/// provider counts, so a client that reads slowly never ends its own stream. Noting a wait costs one clock reading: there is one timer
/// per stream, which looks at the last wait when it is due, not one per read.
/// </summary>
public sealed class StreamIdleWatch : IDisposable
{
    private readonly CancellationTokenSource _stream;
    private readonly long _limitMs;
    private readonly Timer _timer;
    private long _waitingSince; // 0: not waiting
    private volatile bool _expired;

    public StreamIdleWatch(TimeSpan limit, CancellationTokenSource stream)
    {
        _stream = stream;
        _limitMs = (long)limit.TotalMilliseconds;
        _timer = new Timer(static watch => ((StreamIdleWatch)watch!).Check(), this, _limitMs, Timeout.Infinite);
    }

    /// <summary>Whether this ended the stream.</summary>
    public bool Expired => _expired;

    public void Waiting() => Volatile.Write(ref _waitingSince, Environment.TickCount64);

    public void Arrived() => Volatile.Write(ref _waitingSince, 0);

    public void Dispose() => _timer.Dispose();

    private void Check()
    {
        try
        {
            var since = Volatile.Read(ref _waitingSince);
            var waited = since == 0 ? 0 : Environment.TickCount64 - since;
            if (waited < _limitMs)
            {
                _timer.Change(_limitMs - waited, Timeout.Infinite);
                return;
            }

            _expired = true;
            _stream.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The stream ended while the timer was due.
        }
    }
}

/// <summary>The provider sent nothing for longer than <see cref="ProviderCall.StreamIdleTimeout"/>: the stream is broken like one whose connection was lost.</summary>
public sealed class StreamIdleException : IOException
{
    public StreamIdleException()
        : base("The provider sent nothing for longer than the stream idle limit.")
    {
    }

    public StreamIdleException(string message)
        : base(message)
    {
    }

    public StreamIdleException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fors.Infrastructure.Stores;

public enum InvalidationKind
{
    Keys = 0,
    Config = 1,
}

/// <summary>Cross-instance cache invalidation (key revoked, config changed). Redis pub/sub in production.</summary>
public interface IInvalidationBus
{
    Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// Calls <paramref name="handler"/> for every change, and for every kind after a break in the connection: what was published meanwhile is lost.
    /// </summary>
    IDisposable Subscribe(Action<InvalidationKind> handler);

    /// <summary>Whether changes arrive right now, so that something cached can be trusted not to have been revoked.</summary>
    bool IsConnected => true;
}

public sealed class InMemoryInvalidationBus : IInvalidationBus
{
    private readonly List<Action<InvalidationKind>> _handlers = [];
    private readonly Lock _lock = new();

    public Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken)
    {
        Action<InvalidationKind>[] handlers;
        lock (_lock)
        {
            handlers = [.. _handlers];
        }

        foreach (var handler in handlers)
        {
            handler(kind);
        }

        return Task.CompletedTask;
    }

    public IDisposable Subscribe(Action<InvalidationKind> handler)
    {
        lock (_lock)
        {
            _handlers.Add(handler);
        }

        return new Unsubscriber(() =>
        {
            lock (_lock)
            {
                _handlers.Remove(handler);
            }
        });
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

public sealed partial class RedisInvalidationBus(IConnectionMultiplexer redis, ILogger<RedisInvalidationBus> logger) : IInvalidationBus
{
    private static readonly RedisChannel Channel = RedisKeys.InvalidateChannel;

    private readonly ISubscriber _state = redis.GetSubscriber(); // asked for every request with a cached key

    public bool IsConnected => _state.IsConnected(Channel);

    public Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken) =>
        redis.GetSubscriber().PublishAsync(Channel, kind.ToString()).AnsweredAsync();

    public IDisposable Subscribe(Action<InvalidationKind> handler)
    {
        var subscriber = redis.GetSubscriber();
        Action<RedisChannel, RedisValue> callback = (_, value) =>
        {
            if (Enum.TryParse<InvalidationKind>(value.ToString(), out var kind))
            {
                handler(kind);
            }
        };
        // Not only for the subscription's connection: with RESP3 it is the same one as for commands. Once too often costs one reload.
        EventHandler<ConnectionFailedEventArgs> restored = (_, _) => _ = CatchUpAsync(subscriber, handler);
        subscriber.Subscribe(Channel, callback);
        redis.ConnectionRestored += restored;
        LogSubscribed(logger);
        return new Unsubscriber(() =>
        {
            redis.ConnectionRestored -= restored;
            subscriber.Unsubscribe(Channel, callback);
        });
    }

    private async Task CatchUpAsync(ISubscriber subscriber, Action<InvalidationKind> handler)
    {
        try
        {
            // The library subscribes again on the new connection. The answer to a ping sent after that says it is done, so nothing falls in between.
            await subscriber.PingAsync().AnsweredAsync();
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or StoreUnavailableException)
        {
            // Gone again; what is cached is dropped all the same, and once more at the next reconnection.
        }

        LogCaughtUp(logger);
        foreach (var kind in Enum.GetValues<InvalidationKind>())
        {
            handler(kind);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The connection to Redis is back; dropping cached keys and configuration, which may have changed meanwhile")]
    private static partial void LogCaughtUp(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Subscribed to cache invalidation channel")]
    private static partial void LogSubscribed(ILogger logger);

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

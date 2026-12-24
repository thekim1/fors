using StackExchange.Redis;

namespace Fors.Infrastructure.Stores;

/// <summary>Whether the shared counters (rate limits, budgets, circuits) can be asked at all, without a round trip.</summary>
public interface ISharedStoreHealth
{
    bool IsDown { get; }
}

/// <summary>
/// Redis counts as down once its connection has been gone for a second. A shorter break is bridged: the client library keeps commands and
/// sends them when it has reconnected. After that, every request would only wait for the library's timeout, so callers refuse at once.
/// </summary>
public sealed class RedisHealth(IConnectionMultiplexer redis, TimeProvider time) : ISharedStoreHealth
{
    private static readonly TimeSpan Bridged = TimeSpan.FromSeconds(1);

    private long _goneSince; // 0: connected when last asked

    public bool IsDown
    {
        get
        {
            if (redis.IsConnected)
            {
                if (Volatile.Read(ref _goneSince) != 0)
                {
                    Volatile.Write(ref _goneSince, 0);
                }

                return false;
            }

            var now = Math.Max(1, time.GetTimestamp());
            var since = Interlocked.CompareExchange(ref _goneSince, now, 0);
            return since != 0 && time.GetElapsedTime(since, now) >= Bridged;
        }
    }
}

/// <summary>The in-memory stores are always there.</summary>
public sealed class InMemoryStoreHealth : ISharedStoreHealth
{
    public bool IsDown => false;
}

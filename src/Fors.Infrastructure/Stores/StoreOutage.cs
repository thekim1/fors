using Npgsql;
using StackExchange.Redis;

namespace Fors.Infrastructure.Stores;

/// <summary>Postgres or Redis cannot be reached, or did not answer in time.</summary>
public sealed class StoreUnavailableException : Exception
{
    public StoreUnavailableException()
        : this("A shared store cannot be reached.")
    {
    }

    public StoreUnavailableException(string message)
        : base(message)
    {
    }

    public StoreUnavailableException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Tells an outage of Postgres or Redis, which passes, from a fault in the gateway (docs/runbook.md, "When Postgres or Redis is down").</summary>
public static class StoreOutage
{
    /// <summary>
    /// Whether <paramref name="exception"/>, or what caused it, says that a store is away. A command the store refused (missing rights, a
    /// script error) is a fault, not an outage.
    /// </summary>
    public static bool IsOutage(Exception? exception)
    {
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            if (ex is StoreUnavailableException or RedisConnectionException or RedisTimeoutException or NpgsqlException { IsTransient: true }
                or PostgresException { SqlState: PostgresErrorCodes.AdminShutdown or PostgresErrorCodes.CrashShutdown })
            {
                return true;
            }
        }

        return false;
    }
}

using StackExchange.Redis;

namespace Fors.Infrastructure.Stores;

/// <summary>How the stores call Redis: every awaited call goes through <see cref="AnsweredAsync{T}"/>.</summary>
internal static class RedisCommands
{
    /// <summary>
    /// What Redis answered. A connection that breaks while a command is being written also comes out of StackExchange.Redis as plain .NET
    /// exceptions, among them a cancellation nobody asked for. They become a <see cref="StoreUnavailableException"/>, so that callers
    /// take them neither for a fault in the gateway nor for their own cancellation.
    /// </summary>
    public static async Task<T> AnsweredAsync<T>(this Task<T> call)
    {
        try
        {
            return await call;
        }
        catch (Exception ex) when (IsBrokenConnection(ex))
        {
            throw new StoreUnavailableException("The connection to Redis broke.", ex);
        }
    }

    /// <summary>
    /// Whether an exception from a call to Redis that is not one of the library's own means that the connection broke: its pipe was
    /// closed or taken down during the write, or the command was cancelled (the calls take no cancellation token).
    /// </summary>
    internal static bool IsBrokenConnection(Exception ex) => ex is InvalidOperationException or ArgumentOutOfRangeException or OperationCanceledException;

    /// <summary>
    /// Deletes keys with <c>DEL</c>. <c>IDatabase.KeyDeleteAsync</c> sends <c>UNLINK</c> to
    /// Redis 4 and later, which the restricted ACL user (<c>deploy/redis/users.acl.example</c>) may not run (deployed ACL files would have
    /// to change), so a delete failed with NOPERM.
    /// </summary>
    public static Task DeleteKeysAsync(this IDatabase db, RedisKey[] keys, CommandFlags flags = CommandFlags.None) =>
        db.ExecuteAsync("DEL", keys.Cast<object>().ToArray(), flags).AnsweredAsync();
}

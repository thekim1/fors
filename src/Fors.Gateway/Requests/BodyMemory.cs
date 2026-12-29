using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace Fors.Gateway.Requests;

/// <summary>
/// How much memory the request bodies in progress hold together, and the limit on it (<see cref="GatewayOptions.MaxBufferedBodyBytes"/>).
/// Bodies up to <see cref="Uncounted"/> are not counted: their number is what limits them, and ordinary requests cost nothing here.
/// </summary>
public sealed class BodyMemory(IOptionsMonitor<GatewayOptions> options)
{
    /// <summary>The buffer every body starts with, however large it says it is: the rest is taken as the bytes arrive.</summary>
    internal const int Uncounted = 64 * 1024;

    private readonly ConcurrentDictionary<Guid, long> _byKey = new();
    private long _used;

    /// <summary>What the bodies in progress hold now.</summary>
    internal long Used => Interlocked.Read(ref _used);

    /// <summary>What one request holds, for the key that sent it. Nothing until <see cref="Hold.TryGrow"/>.</summary>
    internal Hold For(Guid keyId) => new(this, keyId);

    /// <summary>The limit for all, and for one key: half, so that one key cannot take it all, but always one body of the largest size.</summary>
    internal static (long All, long PerKey) Limits(GatewayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var largest = Math.Max(Math.Max(options.MaxRequestBodyBytes, options.MaxAudioRequestBodyBytes), Math.Max(options.MaxImageRequestBodyBytes, options.MaxDocumentRequestBodyBytes)) + 1;
        var all = Math.Max(largest, options.MaxBufferedBodyBytes > 0 ? options.MaxBufferedBodyBytes : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4);
        return (all, Math.Max(largest, all / 2));
    }

    /// <summary>The size of the next buffer when one of <paramref name="length"/> bytes is full: twice as large, but no larger than the body can be.</summary>
    internal static long NextSize(int length, long? contentLength, long maxBytes) =>
        Math.Min(length * 2L, (contentLength is { } announced && announced >= length ? Math.Min(announced, maxBytes) : maxBytes) + 1);

    private bool TryAdd(Guid keyId, long bytes)
    {
        var (all, perKey) = Limits(options.CurrentValue);
        if (Interlocked.Add(ref _used, bytes) <= all && _byKey.AddOrUpdate(keyId, bytes, (_, held) => held + bytes) is var held)
        {
            if (held <= perKey)
            {
                return true;
            }

            RemoveFromKey(keyId, bytes);
        }

        Interlocked.Add(ref _used, -bytes);
        return false;
    }

    private void Remove(Guid keyId, long bytes)
    {
        RemoveFromKey(keyId, bytes);
        Interlocked.Add(ref _used, -bytes);
    }

    private void RemoveFromKey(Guid keyId, long bytes)
    {
        if (_byKey.AddOrUpdate(keyId, 0, (_, held) => held - bytes) == 0)
        {
            _byKey.TryRemove(KeyValuePair.Create(keyId, 0L)); // only if nothing was added since
        }
    }

    /// <summary>The memory one request's body holds, given back by <see cref="Dispose"/>.</summary>
    internal sealed class Hold(BodyMemory memory, Guid keyId) : IDisposable
    {
        private long _bytes;

        /// <summary>Raises what this request holds to <paramref name="size"/> bytes; false when there is no room, and nothing changes.</summary>
        public bool TryGrow(long size)
        {
            if (size <= Uncounted || size <= _bytes)
            {
                return true;
            }

            if (!memory.TryAdd(keyId, size - _bytes))
            {
                return false;
            }

            _bytes = size;
            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _bytes, 0) is > 0 and var held)
            {
                memory.Remove(keyId, held);
            }
        }
    }
}

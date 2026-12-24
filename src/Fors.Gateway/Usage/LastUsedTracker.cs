using Fors.Domain.Entities;

namespace Fors.Gateway.Usage;

/// <summary>
/// When this instance last wrote each key's <c>LastUsedAt</c>: the column is kept to the minute, not written per request. The writer loop and
/// the journal loop of <see cref="UsageWriter"/> both use it, so it locks.
/// </summary>
public sealed class LastUsedTracker
{
    public static readonly TimeSpan Resolution = TimeSpan.FromMinutes(1);

    private readonly Dictionary<Guid, DateTimeOffset> _written = [];
    private readonly Lock _lock = new();
    private DateTimeOffset _lastPruned;

    /// <summary>Keys remembered, for tests.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _written.Count;
            }
        }
    }

    /// <summary>
    /// The keys used by <paramref name="records"/> whose column is at least a minute behind, with their last use. A request made through an
    /// integration's credential key counts as a use of both keys.
    /// </summary>
    public IReadOnlyList<(Guid KeyId, DateTimeOffset LastUsed)> Due(IEnumerable<UsageRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        Dictionary<Guid, DateTimeOffset> uses = [];
        foreach (var record in records)
        {
            Use(record.VirtualKeyId, record.Timestamp);
            if (record.ViaKeyId is { } via)
            {
                Use(via, record.Timestamp);
            }
        }

        lock (_lock)
        {
            return [.. uses.Where(u => !_written.TryGetValue(u.Key, out var written) || u.Value - written >= Resolution).Select(u => (u.Key, u.Value))];
        }

        void Use(Guid key, DateTimeOffset at)
        {
            if (!uses.TryGetValue(key, out var last) || at > last)
            {
                uses[key] = at;
            }
        }
    }

    /// <summary>Notes what was committed, and now and then forgets keys not written for a while, so only recently active keys are held.</summary>
    public void Written(IReadOnlyList<(Guid KeyId, DateTimeOffset LastUsed)> keys, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(keys);
        lock (_lock)
        {
            foreach (var (keyId, last) in keys)
            {
                // The other loop may have written a later use meanwhile.
                if (!_written.TryGetValue(keyId, out var written) || last > written)
                {
                    _written[keyId] = last;
                }
            }

            if (now - _lastPruned < Resolution)
            {
                return;
            }

            _lastPruned = now;
            foreach (var (keyId, written) in _written)
            {
                if (now - written >= Resolution)
                {
                    _written.Remove(keyId);
                }
            }
        }
    }
}

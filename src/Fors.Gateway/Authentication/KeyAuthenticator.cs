using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Authentication;

/// <summary>
/// Resolves a presented virtual key. Only the HMAC hash is used for lookup; the plaintext key is never logged,
/// cached or stored. Entries are cached briefly and dropped instantly when the admin API publishes a revocation.
/// An entry older than the TTL is still served while one background lookup refreshes it, and concurrent misses for
/// the same key share a single database query. Unknown keys are remembered for the same TTL in a separate, smaller
/// cache, so a client retrying with a deleted or mistyped key does not cost a query per request, and a flood of made-up
/// keys cannot evict real ones. Creating a key publishes an invalidation, which clears both caches.
/// <para>
/// While the database cannot be reached, a cached key keeps working for <see cref="GatewayOptions.KeyStaleMinutes"/>, as long as
/// revocations can arrive (<see cref="IInvalidationBus.IsConnected"/>). A key that is not cached is then a <see cref="StoreUnavailableException"/>.
/// </para>
/// <para>
/// While revocations cannot arrive, a cached key is only good for <see cref="WithoutRevocations"/>: after that the database is
/// asked before the key is used, never afterwards.
/// </para>
/// </summary>
public sealed partial class KeyAuthenticator : IDisposable
{
    /// <summary>How long a request waits for the database.</summary>
    private static readonly TimeSpan LookupWait = TimeSpan.FromSeconds(5);

    /// <summary>How long one lookup, with the database context's retries, may take. Later requests then start a new one.</summary>
    private static readonly TimeSpan LookupLimit = TimeSpan.FromSeconds(10);

    /// <summary>How long a key is used without asking the database while no revocation can arrive. Not 0: a busy key would then cost a query per request.</summary>
    private static readonly TimeSpan WithoutRevocations = TimeSpan.FromSeconds(5);

    /// <summary>Pause between background lookups while the database is away.</summary>
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(2);

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly MemoryCache _unknown = new(new MemoryCacheOptions { SizeLimit = 10_000 });
    private readonly ConcurrentDictionary<string, SharedLoad> _loading = new(StringComparer.Ordinal);
    private readonly VirtualKeyHasher _hasher;
    private readonly IServiceScopeFactory _scopes;
    private readonly IOptionsMonitor<GatewayOptions> _options;
    private readonly TimeProvider _time;
    private readonly IInvalidationBus _bus;
    private readonly ILogger<KeyAuthenticator> _logger;
    private readonly IDisposable _subscription;
    private CancellationTokenSource _generation = new();
    private long _databaseFailedAt; // timestamp of the last failed lookup; 0 when the last one succeeded

    private sealed record CachedKey(VirtualKey Key, DateTimeOffset LoadedAt);

    /// <summary>A database lookup in progress, and the cache generation it started in.</summary>
    private sealed record SharedLoad(Task<VirtualKey?> Task, CancellationToken Generation);

    public KeyAuthenticator(VirtualKeyHasher hasher, IServiceScopeFactory scopes, IOptionsMonitor<GatewayOptions> options, IInvalidationBus bus, TimeProvider time,
        ILogger<KeyAuthenticator> logger)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        _logger = logger;
        _hasher = hasher;
        _scopes = scopes;
        _options = options;
        _time = time;
        _subscription = bus.Subscribe(kind =>
        {
            if (kind == InvalidationKind.Keys)
            {
                InvalidateAll();
            }
        });
    }

    public static string? ExtractKey(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return auth["Bearer ".Length..].Trim();
        }

        // Anthropic SDKs use x-api-key; Azure OpenAI SDKs use api-key.
        foreach (var header in (string[])["x-api-key", "api-key"])
        {
            if (request.Headers.TryGetValue(header, out var value) && !StringValues.IsNullOrEmpty(value))
            {
                return value.ToString().Trim();
            }
        }

        return null;
    }

    /// <summary>The key if it is in the cache (fresh or stale); never queries the database. For throttled client addresses.</summary>
    public VirtualKey? FindCached(string? presentedKey) =>
        VirtualKeyHasher.LooksLikeKey(presentedKey) && _cache.TryGetValue(_hasher.Hash(presentedKey!), out CachedKey? cached) && cached is not null
        && _time.GetUtcNow() - cached.LoadedAt is var age && (IsFresh(age) || MayServeStale(age)) ? cached.Key : null;

    private TimeSpan Ttl => TimeSpan.FromSeconds(_options.CurrentValue.KeyCacheSeconds);

    private bool DatabaseIsAway => Volatile.Read(ref _databaseFailedAt) != 0;

    /// <summary>Whether a key loaded <paramref name="age"/> ago is used as it is.</summary>
    private bool IsFresh(TimeSpan age) => age < Ttl && (age < WithoutRevocations || _bus.IsConnected);

    /// <summary>Whether a key loaded <paramref name="age"/> ago, no longer fresh, is used while the database is asked in the background.</summary>
    private bool MayServeStale(TimeSpan age) => (age < Ttl * 2 && _bus.IsConnected) || (DatabaseIsAway && MayOutlive(age));

    /// <summary>Whether a key loaded <paramref name="age"/> ago may still be used when the database cannot be asked.</summary>
    private bool MayOutlive(TimeSpan age) => age < TimeSpan.FromMinutes(_options.CurrentValue.KeyStaleMinutes) && _bus.IsConnected;

    public async Task<VirtualKey?> FindAsync(string? presentedKey, CancellationToken cancellationToken)
    {
        if (!VirtualKeyHasher.LooksLikeKey(presentedKey))
        {
            return null;
        }

        var hash = _hasher.Hash(presentedKey!);
        var ttl = Ttl;
        if (_cache.TryGetValue(hash, out CachedKey? cached) && cached is not null)
        {
            var age = _time.GetUtcNow() - cached.LoadedAt;
            if (IsFresh(age))
            {
                return cached.Key;
            }

            if (MayServeStale(age))
            {
                RefreshInBackground(hash, ttl);
                return cached.Key;
            }

            // Not used for a while, or it may have been revoked unnoticed: ask the database, and use what is cached only if it does not answer.
            try
            {
                return await LookUpAsync(hash, ttl, cancellationToken);
            }
            catch (StoreUnavailableException) when (MayOutlive(age))
            {
                return cached.Key;
            }
        }

        if (_unknown.TryGetValue(hash, out DateTimeOffset unknownSince) && _time.GetUtcNow() - unknownSince < ttl)
        {
            return null;
        }

        return await LookUpAsync(hash, ttl, cancellationToken);
    }

    private async Task<VirtualKey?> LookUpAsync(string hash, TimeSpan ttl, CancellationToken cancellationToken)
    {
        try
        {
            return await LoadSharedAsync(hash, ttl).WaitAsync(LookupWait, cancellationToken);
        }
        catch (TimeoutException ex)
        {
            DatabaseFailed(ex);
            throw new StoreUnavailableException("The database did not answer in time.", ex);
        }
    }

    /// <summary>A lookup nobody waits for. While the database is away, one in every <see cref="RetryPause"/> for all keys together, to notice when it is back.</summary>
    private void RefreshInBackground(string hash, TimeSpan ttl)
    {
        if (Volatile.Read(ref _databaseFailedAt) is var failed and not 0
            && (_time.GetElapsedTime(failed) < RetryPause
                || Interlocked.CompareExchange(ref _databaseFailedAt, Math.Max(1, _time.GetTimestamp()), failed) != failed))
        {
            return;
        }

        _ = LoadSharedAsync(hash, ttl); // its failure is noted there, and the cached entry stays
    }

    private void DatabaseFailed(Exception ex)
    {
        if (Interlocked.Exchange(ref _databaseFailedAt, Math.Max(1, _time.GetTimestamp())) == 0)
        {
            LogDatabaseAway(_logger, ex.GetType().Name, _options.CurrentValue.KeyStaleMinutes);
        }
    }

    private void DatabaseAnswered()
    {
        if (DatabaseIsAway && Interlocked.Exchange(ref _databaseFailedAt, 0) != 0)
        {
            LogDatabaseBack(_logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database cannot be asked about keys ({ExceptionType}). Keys in memory keep working for up to {Minutes} minutes while Redis is connected; other keys are refused with 503")]
    private static partial void LogDatabaseAway(ILogger logger, string exceptionType, int minutes);

    [LoggerMessage(Level = LogLevel.Information, Message = "The database answers about keys again")]
    private static partial void LogDatabaseBack(ILogger logger);

    /// <summary>
    /// One database lookup per key hash at a time, not tied to any single request's cancellation. A lookup that started
    /// before the latest invalidation is not shared: it may have read the key before a revocation, so a new one starts.
    /// </summary>
    private Task<VirtualKey?> LoadSharedAsync(string hash, TimeSpan ttl)
    {
        // Captured before the query: if a revocation lands while it runs, the result is neither cached nor shared.
        var generation = CurrentGeneration();
        // A finished lookup is still registered until its finally block removes it; sharing it would hand out an answer
        // read before this call (for example "unknown" for a key created since), so only a running one is shared.
        if (_loading.TryGetValue(hash, out var running) && !running.Generation.IsCancellationRequested && !running.Task.IsCompleted)
        {
            return running.Task;
        }

        var load = new TaskCompletionSource<VirtualKey?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new SharedLoad(load.Task, generation);
        if (!(running is null ? _loading.TryAdd(hash, entry) : _loading.TryUpdate(hash, entry, running)))
        {
            return LoadSharedAsync(hash, ttl); // another request registered a lookup first
        }

        // Nobody may be waiting any more when it fails.
        _ = load.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        _ = Task.Run(async () =>
        {
            using var limit = new CancellationTokenSource(LookupLimit);
            try
            {
                var key = await LoadAsync(hash, ttl, generation, limit.Token);
                DatabaseAnswered();
                load.SetResult(key);
            }
            catch (Exception ex) when (limit.IsCancellationRequested || StoreOutage.IsOutage(ex))
            {
                DatabaseFailed(ex);
                load.SetException(new StoreUnavailableException("The database cannot be reached.", ex));
            }
            catch (Exception ex)
            {
                load.SetException(ex);
            }
            finally
            {
                _loading.TryRemove(new KeyValuePair<string, SharedLoad>(hash, entry));
            }
        });
        return load.Task;
    }

    private CancellationToken CurrentGeneration()
    {
        try
        {
            return Volatile.Read(ref _generation).Token;
        }
        catch (ObjectDisposedException)
        {
            return new CancellationToken(canceled: true); // invalidated this instant: don't cache or share
        }
    }

    private async Task<VirtualKey?> LoadAsync(string hash, TimeSpan ttl, CancellationToken generation, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var key = await db.VirtualKeys.AsNoTracking()
            .Include(k => k.Team).ThenInclude(t => t!.Department)
            .Include(k => k.Integration)
            .FirstOrDefaultAsync(k => k.KeyHash == hash, cancellationToken);
        if (key is null)
        {
            _cache.Remove(hash);
            if (ttl > TimeSpan.Zero && !generation.IsCancellationRequested)
            {
                using var unknown = _unknown.CreateEntry(hash);
                // Freshness is checked against TimeProvider like the positive cache; the cache's own expiry only evicts.
                unknown.Value = _time.GetUtcNow();
                unknown.AbsoluteExpirationRelativeToNow = ttl;
                unknown.Size = 1;
                unknown.AddExpirationToken(new CancellationChangeToken(generation));
            }

            return null;
        }

        // Read-only from here on: the allow-lists are indexed once instead of scanned on every request.
        key.IndexAllowLists();
        if (key is { IntegrationRole: IntegrationRole.Credential, IntegrationId: { } integrationId })
        {
            // A credential key carries its integration's assigned keys, so using one is a lookup, not a query
            // (docs/integrations.md). Any key, team or department change publishes Keys, which drops this entry.
            var assigned = await db.VirtualKeys.AsNoTracking()
                .Include(k => k.Team).ThenInclude(t => t!.Department)
                .Where(k => k.IntegrationId == integrationId && k.IntegrationRole == IntegrationRole.Assigned && k.RevokedAt == null)
                .OrderBy(k => k.Name).ThenBy(k => k.Id)
                .ToListAsync(cancellationToken);
            foreach (var assignedKey in assigned)
            {
                assignedKey.Integration = key.Integration;
                // The credential key's residencies are an upper bound on every key it acts as: narrowed here, once.
                assignedKey.BoundBy(key);
                assignedKey.IndexAllowLists();
            }

            // Revoked ones by id only, so acting as one answers key_revoked rather than "not assigned".
            var revoked = await db.VirtualKeys.AsNoTracking()
                .Where(k => k.IntegrationId == integrationId && k.IntegrationRole == IntegrationRole.Assigned && k.RevokedAt != null)
                .Select(k => k.Id)
                .ToListAsync(cancellationToken);
            key.IndexAssignedKeys(assigned, revoked);
            if (key.IntegrationScopes.Contains(IntegrationScopes.OrganisationRead))
            {
                // The whole organisation for /v1/fors/context: creating, changing or deleting a department or team publishes Keys.
                key.HoldOrganisation(await db.Departments.AsNoTracking()
                    .Include(d => d.Teams)
                    .OrderBy(d => d.Name).ThenBy(d => d.Id)
                    .ToListAsync(cancellationToken));
            }
        }
        if (ttl > TimeSpan.Zero && !generation.IsCancellationRequested)
        {
            using var entry = _cache.CreateEntry(hash);
            entry.Value = new CachedKey(key, _time.GetUtcNow());
            // Kept past the TTL so a busy key is refreshed in the background instead of missing, and for an outage of the database.
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromTicks(Math.Max((ttl * 2).Ticks, TimeSpan.FromMinutes(_options.CurrentValue.KeyStaleMinutes).Ticks));
            entry.Size = 1;
            entry.AddExpirationToken(new CancellationChangeToken(generation));
        }

        return key;
    }

    public void InvalidateAll()
    {
        var old = Interlocked.Exchange(ref _generation, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _generation.Dispose();
        _cache.Dispose();
        _unknown.Dispose();
    }
}

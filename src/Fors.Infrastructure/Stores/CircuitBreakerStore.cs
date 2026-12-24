using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Fors.Infrastructure.Stores;

public enum CircuitState
{
    Closed = 0,
    Open = 1,
}

/// <summary>Why a provider's circuit is open.</summary>
public enum CircuitReason
{
    /// <summary>Too many failures in a short time.</summary>
    Failures = 0,

    /// <summary>An operator opened it.</summary>
    Operator = 1,

    /// <summary>The provider rejected the stored credential.</summary>
    CredentialRejected = 2,

    /// <summary>The provider's account is out of credit.</summary>
    OutOfCredit = 3,
}

/// <summary>Providers whose circuit is open and model deployments on cooldown, from one lookup.</summary>
public sealed record CircuitStatus(IReadOnlySet<Guid> OpenProviders, IReadOnlySet<Guid> CoolingDeployments)
{
    public static CircuitStatus None { get; } = new(new HashSet<Guid>(), new HashSet<Guid>());

    /// <summary>The provider's circuit is open or the deployment is on cooldown: try it only after everything else.</summary>
    public bool IsUnavailable(Guid providerId, Guid deploymentId) => OpenProviders.Contains(providerId) || CoolingDeployments.Contains(deploymentId);
}

/// <summary>
/// Shared per-provider circuit breaker state and per-deployment cooldowns, so all gateway instances and the admin API
/// agree. A cooldown is what a provider asked for with <c>Retry-After</c> (a quota, not a health problem), so it
/// applies to the one deployment and does not count against the provider's circuit.
/// </summary>
public interface ICircuitBreakerStore
{
    /// <summary>The providers whose circuit is open, and why.</summary>
    Task<IReadOnlyDictionary<Guid, CircuitReason>> GetOpenAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken);

    /// <summary>Open circuits of <paramref name="providerIds"/> and cooldowns of <paramref name="deploymentIds"/> in one round trip.</summary>
    Task<CircuitStatus> GetStatusAsync(IReadOnlyCollection<Guid> providerIds, IReadOnlyCollection<Guid> deploymentIds, CancellationToken cancellationToken);

    Task RecordFailureAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Takes the deployment out of rotation for <paramref name="duration"/>; an existing longer cooldown is kept.</summary>
    Task CoolDownAsync(Guid deploymentId, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the circuit for <paramref name="duration"/> at once, for a <paramref name="reason"/> that further attempts cannot
    /// change. An operator's decision is kept. Not waited for: the request goes on to its next provider meanwhile.
    /// </summary>
    Task PauseAsync(Guid providerId, CircuitReason reason, TimeSpan duration, CancellationToken cancellationToken);

    Task RecordSuccessAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Closing the circuit also ends the quiet time of <see cref="ClaimAccountAlertAsync"/>: whoever closes it says that the account works again.</summary>
    Task SetStateAsync(Guid providerId, CircuitState state, TimeSpan? openFor, CancellationToken cancellationToken);

    /// <summary>
    /// True for the one gateway instance that shall send the alert that the provider's account does not work; then false for
    /// <paramref name="quietFor"/>, for this provider and <paramref name="reason"/>.
    /// </summary>
    Task<bool> ClaimAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan quietFor, CancellationToken cancellationToken);

    /// <summary>The claimed alert was not delivered: it may be claimed again after <paramref name="after"/>.</summary>
    Task RetryAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan after, CancellationToken cancellationToken);

    /// <summary>The provider has a new credential: its next account failure is news again.</summary>
    Task ClearAccountAlertsAsync(Guid providerId, CancellationToken cancellationToken);
}

public sealed class CircuitBreakerOptions
{
    public const string SectionName = "CircuitBreaker";

    public int FailureThreshold { get; set; } = 5;
    public TimeSpan SamplingWindow { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The longest cooldown a provider's <c>Retry-After</c> can put a deployment on; zero ignores <c>Retry-After</c>.</summary>
    [System.ComponentModel.DataAnnotations.Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a provider goes last after it rejected the credential or said the account is out of credit; then one request
    /// tries it again. Zero does not pause: every request tries the provider first and falls back.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan AccountPauseDuration { get; set; } = TimeSpan.FromMinutes(5);
}

public sealed class InMemoryCircuitBreakerStore(TimeProvider time, Microsoft.Extensions.Options.IOptions<CircuitBreakerOptions> options) : ICircuitBreakerStore
{
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Until, CircuitReason Reason)> _openUntil = new();
    private readonly ConcurrentDictionary<Guid, List<DateTimeOffset>> _failures = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _coolUntil = new();
    private readonly ConcurrentDictionary<(Guid, CircuitReason), DateTimeOffset> _alertedUntil = new();

    public Task<IReadOnlyDictionary<Guid, CircuitReason>> GetOpenAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken)
    {
        var open = new Dictionary<Guid, CircuitReason>();
        foreach (var id in providerIds)
        {
            if (Open(id) is { } reason)
            {
                open[id] = reason;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, CircuitReason>>(open);
    }

    private CircuitReason? Open(Guid providerId) =>
        _openUntil.TryGetValue(providerId, out var open) && open.Until > time.GetUtcNow() ? open.Reason : null;

    public Task<CircuitStatus> GetStatusAsync(IReadOnlyCollection<Guid> providerIds, IReadOnlyCollection<Guid> deploymentIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var open = providerIds.Where(id => Open(id) is not null).ToHashSet();
        var cooling = deploymentIds.Where(id => _coolUntil.TryGetValue(id, out var until) && until > now).ToHashSet();
        return Task.FromResult(open.Count == 0 && cooling.Count == 0 ? CircuitStatus.None : new CircuitStatus(open, cooling));
    }

    public Task CoolDownAsync(Guid deploymentId, TimeSpan duration, CancellationToken cancellationToken)
    {
        var until = time.GetUtcNow() + duration;
        _coolUntil.AddOrUpdate(deploymentId, until, (_, existing) => existing > until ? existing : until);
        return Task.CompletedTask;
    }

    public Task RecordFailureAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var o = options.Value;
        var list = _failures.GetOrAdd(providerId, _ => []);
        lock (list)
        {
            list.RemoveAll(t => t < now - o.SamplingWindow);
            list.Add(now);
            if (list.Count >= o.FailureThreshold)
            {
                if (Open(providerId) is null or CircuitReason.Failures)
                {
                    _openUntil[providerId] = (now + o.BreakDuration, CircuitReason.Failures);
                }

                list.Clear();
            }
        }

        return Task.CompletedTask;
    }

    public Task PauseAsync(Guid providerId, CircuitReason reason, TimeSpan duration, CancellationToken cancellationToken)
    {
        if (Open(providerId) != CircuitReason.Operator)
        {
            _openUntil[providerId] = (time.GetUtcNow() + duration, reason);
        }

        return Task.CompletedTask;
    }

    public Task RecordSuccessAsync(Guid providerId, CancellationToken cancellationToken)
    {
        if (_failures.TryGetValue(providerId, out var list))
        {
            lock (list)
            {
                list.Clear();
            }
        }

        return Task.CompletedTask;
    }

    public Task SetStateAsync(Guid providerId, CircuitState state, TimeSpan? openFor, CancellationToken cancellationToken)
    {
        if (state == CircuitState.Open)
        {
            _openUntil[providerId] = (time.GetUtcNow() + (openFor ?? options.Value.BreakDuration), CircuitReason.Operator);
        }
        else
        {
            _openUntil.TryRemove(providerId, out _);
            _failures.TryRemove(providerId, out _);
            return ClearAccountAlertsAsync(providerId, cancellationToken);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ClaimAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan quietFor, CancellationToken cancellationToken)
    {
        var (key, now) = ((providerId, reason), time.GetUtcNow());
        var claimed = _alertedUntil.TryGetValue(key, out var until)
            ? until <= now && _alertedUntil.TryUpdate(key, now + quietFor, until)
            : _alertedUntil.TryAdd(key, now + quietFor);
        return Task.FromResult(claimed);
    }

    public Task RetryAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan after, CancellationToken cancellationToken)
    {
        if (_alertedUntil.TryGetValue((providerId, reason), out var until))
        {
            _alertedUntil.TryUpdate((providerId, reason), time.GetUtcNow() + after, until);
        }

        return Task.CompletedTask;
    }

    public Task ClearAccountAlertsAsync(Guid providerId, CancellationToken cancellationToken)
    {
        _alertedUntil.TryRemove((providerId, CircuitReason.CredentialRejected), out _);
        _alertedUntil.TryRemove((providerId, CircuitReason.OutOfCredit), out _);
        return Task.CompletedTask;
    }
}

public sealed class RedisCircuitBreakerStore(IConnectionMultiplexer redis, IOptions<CircuitBreakerOptions> options) : ICircuitBreakerStore
{
    // The value of an open circuit's key says why it is open; earlier versions only look at whether the key exists.
    private const string Automatic = "auto";
    private const string Forced = "forced";
    private const string Credential = "credential";
    private const string Credit = "credit";

    // A circuit already open for another reason stays open longer than this would keep it, so it is left alone.
    private const string FailureScript = """
        local n = redis.call('INCR', KEYS[1])
        if n == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
        if n >= tonumber(ARGV[2]) then
          local open = redis.call('GET', KEYS[2])
          if not open or open == 'auto' then redis.call('SET', KEYS[2], 'auto', 'EX', ARGV[3]) end
          redis.call('DEL', KEYS[1])
          return 1
        end
        return 0
        """;

    private const string PauseScript = """
        if redis.call('GET', KEYS[1]) ~= 'forced' then redis.call('SET', KEYS[1], ARGV[1], 'PX', ARGV[2]) end
        return 0
        """;

    // Never shortens a cooldown: SET only creates the key, PEXPIRE GT only lengthens it (Redis 7+; both in the gateway ACL).
    private const string CooldownScript = """
        if not redis.call('SET', KEYS[1], 'retry-after', 'NX', 'PX', ARGV[1]) then
          redis.call('PEXPIRE', KEYS[1], ARGV[1], 'GT')
        end
        return 0
        """;

    private static RedisKey OpenKey(Guid id) => RedisKeys.CircuitOpen(id);
    private static RedisKey FailKey(Guid id) => RedisKeys.CircuitFailures(id);

    public async Task<IReadOnlyDictionary<Guid, CircuitReason>> GetOpenAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken)
    {
        var open = new Dictionary<Guid, CircuitReason>();
        if (providerIds.Count == 0)
        {
            return open;
        }

        var ids = providerIds.ToArray();
        var values = await redis.GetDatabase().StringGetAsync([.. ids.Select(OpenKey)]).AnsweredAsync();
        for (var i = 0; i < ids.Length; i++)
        {
            if (values[i].HasValue)
            {
                open[ids[i]] = (string?)values[i] switch
                {
                    Forced => CircuitReason.Operator,
                    Credential => CircuitReason.CredentialRejected,
                    Credit => CircuitReason.OutOfCredit,
                    _ => CircuitReason.Failures,
                };
            }
        }

        return open;
    }

    public async Task<CircuitStatus> GetStatusAsync(IReadOnlyCollection<Guid> providerIds, IReadOnlyCollection<Guid> deploymentIds, CancellationToken cancellationToken)
    {
        if (providerIds.Count == 0 && deploymentIds.Count == 0)
        {
            return CircuitStatus.None;
        }

        // One MGET for both: circuits by provider, then cooldowns by deployment.
        var providers = providerIds.ToArray();
        var deployments = deploymentIds.ToArray();
        var keys = new RedisKey[providers.Length + deployments.Length];
        for (var i = 0; i < providers.Length; i++)
        {
            keys[i] = OpenKey(providers[i]);
        }

        for (var i = 0; i < deployments.Length; i++)
        {
            keys[providers.Length + i] = RedisKeys.Cooldown(deployments[i]);
        }

        var values = await redis.GetDatabase().StringGetAsync(keys).AnsweredAsync();
        HashSet<Guid>? open = null;
        HashSet<Guid>? cooling = null;
        for (var i = 0; i < values.Length; i++)
        {
            if (!values[i].HasValue)
            {
                continue;
            }

            if (i < providers.Length)
            {
                (open ??= []).Add(providers[i]);
            }
            else
            {
                (cooling ??= []).Add(deployments[i - providers.Length]);
            }
        }

        return open is null && cooling is null ? CircuitStatus.None
            : new CircuitStatus(open ?? CircuitStatus.None.OpenProviders, cooling ?? CircuitStatus.None.CoolingDeployments);
    }

    public Task CoolDownAsync(Guid deploymentId, TimeSpan duration, CancellationToken cancellationToken) =>
        redis.GetDatabase().ScriptEvaluateAsync(CooldownScript, [RedisKeys.Cooldown(deploymentId)], [Math.Max(1, (long)duration.TotalMilliseconds)]).AnsweredAsync();

    public Task RecordFailureAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var o = options.Value;
        return redis.GetDatabase().ScriptEvaluateAsync(
            FailureScript,
            [FailKey(providerId), OpenKey(providerId)],
            [(long)o.SamplingWindow.TotalSeconds, o.FailureThreshold, (long)o.BreakDuration.TotalSeconds]).AnsweredAsync();
    }

    public Task PauseAsync(Guid providerId, CircuitReason reason, TimeSpan duration, CancellationToken cancellationToken) =>
        redis.GetDatabase().ScriptEvaluateAsync(
            PauseScript,
            [OpenKey(providerId)],
            [reason switch
            {
                CircuitReason.CredentialRejected => Credential,
                CircuitReason.OutOfCredit => Credit,
                CircuitReason.Operator => Forced,
                _ => Automatic,
            }, Math.Max(1, (long)duration.TotalMilliseconds)],
            CommandFlags.FireAndForget).AnsweredAsync();

    /// <summary>Fire-and-forget: called on every successful provider call, before the response starts.</summary>
    public Task RecordSuccessAsync(Guid providerId, CancellationToken cancellationToken) =>
        redis.GetDatabase().DeleteKeysAsync([FailKey(providerId)], CommandFlags.FireAndForget);

    public async Task SetStateAsync(Guid providerId, CircuitState state, TimeSpan? openFor, CancellationToken cancellationToken)
    {
        var db = redis.GetDatabase();
        if (state == CircuitState.Open)
        {
            await db.StringSetAsync(OpenKey(providerId), Forced, openFor ?? options.Value.BreakDuration).AnsweredAsync();
        }
        else
        {
            await db.DeleteKeysAsync([OpenKey(providerId), FailKey(providerId), .. AlertKeys(providerId)]);
        }
    }

    private static RedisKey[] AlertKeys(Guid providerId) =>
        [RedisKeys.AccountAlert(providerId, CircuitReason.CredentialRejected), RedisKeys.AccountAlert(providerId, CircuitReason.OutOfCredit)];

    public Task<bool> ClaimAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan quietFor, CancellationToken cancellationToken) =>
        redis.GetDatabase().StringSetAsync(RedisKeys.AccountAlert(providerId, reason), "sent", quietFor, When.NotExists).AnsweredAsync();

    public Task RetryAccountAlertAsync(Guid providerId, CircuitReason reason, TimeSpan after, CancellationToken cancellationToken) =>
        redis.GetDatabase().KeyExpireAsync(RedisKeys.AccountAlert(providerId, reason), after).AnsweredAsync();

    public Task ClearAccountAlertsAsync(Guid providerId, CancellationToken cancellationToken) =>
        redis.GetDatabase().DeleteKeysAsync(AlertKeys(providerId));
}

using System.Collections.Immutable;
using System.Data;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Domain.Networking;
using Fors.Domain.Pii;
using Fors.Domain.Providers;
using Fors.Domain.Routing;
using Fors.Gateway.Authentication;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Routing;

/// <summary>Immutable in-memory view of routing and pricing configuration.</summary>
public sealed class CatalogSnapshot
{
    public CatalogSnapshot(
        IReadOnlyList<ProviderAccount> providers,
        IReadOnlyList<RouteAlias> routes,
        IReadOnlyList<Budget> budgets,
        DateTimeOffset loadedAt,
        IReadOnlyDictionary<Guid, Guid>? keyReplacements = null,
        RoutingRuleSet? rules = null,
        IReadOnlyList<RuleBuildError>? ruleErrors = null,
        ImmutableArray<IPNetwork> trustedProxies = default,
        DateTimeOffset? logAllRequestsUntil = null,
        string? organisationName = null,
        string? oidcAuthority = null,
        PiiFilterSet? piiFilters = null)
    {
        Providers = providers;
        OrganisationName = string.IsNullOrWhiteSpace(organisationName) ? null : organisationName;
        // Only a provider address a client can use; the admin API refuses to sign in through anything else outside Development.
        OidcAuthority = Uri.TryCreate(oidcAuthority, UriKind.Absolute, out var authority) && authority.Scheme == Uri.UriSchemeHttps ? oidcAuthority : null;
        TrustedProxies = trustedProxies.IsDefault ? [] : trustedProxies;
        _logAllRequestsUntil = logAllRequestsUntil;
        var duplicates = new List<string>();
        Routes = ByName(routes, r => r.Name, duplicates);

        // Names are unique per provider; see PublicModelNames for how clients address a model several providers offer.
        var owned = providers.SelectMany(p => p.Deployments.Select(d => (Provider: p.Name, Deployment: d))).OrderBy(x => x.Deployment.Id).ToList();
        var shared = PublicModelNames.SharedNames(owned.Select(x => x.Deployment.Name));
        var byPublic = new Dictionary<string, ModelDeployment>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (provider, deployment) in owned)
        {
            var qualified = PublicModelNames.Qualified(provider, deployment.Name);
            var publicName = shared.Contains(deployment.Name) ? qualified : deployment.Name;
            _names[deployment.Id] = (publicName, qualified);
            if (!byPublic.TryAdd(publicName, deployment))
            {
                duplicates.Add(publicName);
            }

            _qualified.TryAdd(qualified, deployment);

            if (shared.Contains(deployment.Name))
            {
                (ambiguous.TryGetValue(deployment.Name, out var choices) ? choices : ambiguous[deployment.Name] = []).Add(qualified);
            }
        }

        Deployments = byPublic;
        _ambiguous = ambiguous.ToDictionary(a => a.Key, a => (IReadOnlyList<string>)[.. a.Value.Order(StringComparer.OrdinalIgnoreCase)], StringComparer.OrdinalIgnoreCase);
        DuplicateNames = duplicates;
        Budgets = budgets.ToLookup(b => (b.Scope, b.ScopeId));
        LoadedAt = loadedAt;
        KeyReplacements = keyReplacements ?? new Dictionary<Guid, Guid>();
        _previousKeys = KeyRotation.PreviousKeys(KeyReplacements);
        Rules = rules ?? RoutingRuleSet.Empty;
        RuleErrors = ruleErrors ?? [];
        PiiFilters = piiFilters ?? PiiFilterSet.Empty;
    }

    public IReadOnlyList<ProviderAccount> Providers { get; }

    /// <summary>
    /// Model or route names that differ only in case from one already loaded (names are matched case-insensitively, the
    /// database's unique index is case-sensitive). The earlier entry is used; the admin API refuses new duplicates.
    /// </summary>
    public IReadOnlyList<string> DuplicateNames { get; }
    public IReadOnlyDictionary<string, RouteAlias> Routes { get; }
    /// <summary>Deployments by public name (see <see cref="PublicModelNames"/>).</summary>
    public IReadOnlyDictionary<string, ModelDeployment> Deployments { get; }

    private readonly Dictionary<Guid, (string Public, string Qualified)> _names = [];
    private readonly Dictionary<string, ModelDeployment> _qualified = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _ambiguous;

    /// <summary>The deployment's public name (the plain name, or provider/name when several providers have it).</summary>
    public string PublicName(ModelDeployment deployment) => _names.TryGetValue(deployment.Id, out var n) ? n.Public : deployment.Name;

    /// <summary>
    /// For a plain name several providers offer (and no route has), the provider/name choices the client can use; the
    /// gateway refuses to pick one. <c>null</c> when the name is not ambiguous.
    /// </summary>
    public IReadOnlyList<string>? AmbiguousChoices(string model) => Routes.ContainsKey(model) ? null : _ambiguous.GetValueOrDefault(model);
    public ILookup<(BudgetScope Scope, Guid ScopeId), Budget> Budgets { get; }

    /// <summary>Proxies whose <c>X-Forwarded-For</c> is believed (<see cref="ClientAddressMiddleware"/>). Empty = none.</summary>
    public ImmutableArray<IPNetwork> TrustedProxies { get; }

    /// <summary>Until when every request is logged at Information (the admin's switch); null = off, <see cref="DateTimeOffset.MaxValue"/> = no limit.</summary>
    private readonly DateTimeOffset? _logAllRequestsUntil;

    /// <summary>
    /// Whether successful requests are logged at Information too. Checked against the clock on every request, so a
    /// 24-hour switch ends on time even if the snapshot is older.
    /// </summary>
    public bool LogsAllRequests(DateTimeOffset now) => _logAllRequestsUntil is { } until && now < until;

    /// <summary>
    /// The organisation's name from the admin console's branding, handed to integrations on <c>/v1/fors/context</c>; null when
    /// the name is empty. Only this column is loaded, never the logo.
    /// </summary>
    public string? OrganisationName { get; }

    /// <summary>
    /// The sign-in provider's address stored in the admin console's sign-in settings (set in setup mode), handed to integrations
    /// on <c>/v1/fors/context</c> when <c>Gateway:OidcAuthority</c> is empty; null when none is stored or it is not an absolute
    /// https URL. Only this column is loaded: the gateway's database role cannot read the rest of the row (the client secret).
    /// </summary>
    public string? OidcAuthority { get; }

    public DateTimeOffset LoadedAt { get; }
    public IReadOnlyDictionary<Guid, Guid> KeyReplacements { get; }

    private readonly ILookup<Guid, Guid> _previousKeys;

    /// <summary>The key and every key it replaced through rotation. The reverse map is built once per snapshot, not per request.</summary>
    public IReadOnlySet<Guid> KeyLineage(Guid keyId) => KeyRotation.Ancestors(keyId, _previousKeys);

    /// <summary>Compiled routing rules. Rules that failed validation are left out and listed in <see cref="RuleErrors"/>.</summary>
    public RoutingRuleSet Rules { get; }

    public IReadOnlyList<RuleBuildError> RuleErrors { get; }

    /// <summary>The administrators' own kinds of personal data and their exceptions, compiled; reused by the next snapshot unless they changed.</summary>
    public PiiFilterSet PiiFilters { get; }

    /// <summary>Decrypted provider credentials, cached for this snapshot's lifetime (see <see cref="ProviderCredentials"/>).</summary>
    internal ProviderCredentials Credentials { get; } = new();

    private static Dictionary<string, T> ByName<T>(IEnumerable<T> items, Func<T, string> name, List<string> duplicates)
    {
        var byName = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!byName.TryAdd(name(item), item))
            {
                duplicates.Add(name(item));
            }
        }

        return byName;
    }

    /// <summary>Resolves a requested model name to candidate targets: a route alias, or a concrete deployment.</summary>
    public ResolvedModel? Resolve(string model)
    {
        if (Routes.TryGetValue(model, out var route))
        {
            return route.IsEnabled ? new ResolvedModel(route.Name, route.Kind, route.Targets) : null;
        }

        if (Deployments.TryGetValue(model, out var deployment) || _qualified.TryGetValue(model, out deployment))
        {
            var (publicName, qualified) = _names.TryGetValue(deployment.Id, out var n) ? n : (deployment.Name, deployment.Name);
            return new ResolvedModel(publicName, deployment.Kind,
                [new RouteTarget { ModelDeployment = deployment, ModelDeploymentId = deployment.Id, Priority = 0, Weight = 1 }],
                deployment.Name, qualified);
        }

        return null;
    }
}

/// <summary>
/// A requested name resolved to a route or one deployment. For a deployment, <see cref="PlainName"/> and
/// <see cref="QualifiedName"/> are its other names; a key that allows any of them may use it.
/// </summary>
public sealed record ResolvedModel(string Name, ModelKind Kind, IReadOnlyList<RouteTarget> Targets, string? PlainName = null, string? QualifiedName = null)
{
    public bool IsAllowedFor(VirtualKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.IsModelAllowed(Name) || (PlainName is { } plain && key.IsModelAllowed(plain)) || (QualifiedName is { } qualified && key.IsModelAllowed(qualified));
    }
}

/// <summary>
/// Loads and caches the routing catalogue. An admin change (via <see cref="IInvalidationBus"/>) drops the snapshot, so
/// the next request loads a fresh one. When the snapshot merely ages past the TTL it keeps being served while one
/// background refresh replaces it, so requests never wait on the catalogue queries for routine expiry. When a change cannot be loaded,
/// because the database is away, the configuration from before it serves until it can.
/// </summary>
public sealed partial class GatewayCatalog : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IOptionsMonitor<GatewayOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<GatewayCatalog> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly IDisposable _subscription;
    private volatile CatalogSnapshot? _snapshot;

    /// <summary>The last snapshot loaded, also after a change dropped it from <see cref="_snapshot"/>.</summary>
    private volatile CatalogSnapshot? _lastLoaded;

    /// <summary>The last load failed: the background refresh tries again, and requests do not wait for it.</summary>
    private volatile bool _loadFailed;

    /// <summary>How long a request waits for the database, and the pause between background refreshes that fail.</summary>
    private static readonly TimeSpan LoadWait = TimeSpan.FromSeconds(5), RetryPause = TimeSpan.FromSeconds(2);

    /// <summary>How long a background refresh, with the database context's retries, may take.</summary>
    private static readonly TimeSpan RefreshLimit = TimeSpan.FromSeconds(30);

    private int _generation;
    private int _refreshing;

    public GatewayCatalog(IServiceScopeFactory scopes, IOptionsMonitor<GatewayOptions> options, TimeProvider time, IInvalidationBus bus, ILogger<GatewayCatalog> logger)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _scopes = scopes;
        _logger = logger;
        _options = options;
        _time = time;
        _subscription = bus.Subscribe(kind =>
        {
            if (kind == InvalidationKind.Config)
            {
                Invalidate();
            }
        });
    }

    /// <summary>Drops the snapshot. A load that started before this call is not cached, since it may predate the change.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        _snapshot = null;
    }

    /// <summary>The compiled filters of the last load, kept so that a reload without a change compiles nothing.</summary>
    private volatile PiiFilterSet _piiFilters = PiiFilterSet.Empty;

    /// <summary>The snapshot in memory, possibly past its TTL; null before the first load and right after a change.</summary>
    public CatalogSnapshot? Current => _snapshot;

    /// <summary>Whether the configuration has been loaded since the start.</summary>
    public bool HasLoaded => _lastLoaded is not null;

    public async Task<CatalogSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var current = _snapshot;
        var ttl = TimeSpan.FromSeconds(_options.CurrentValue.CatalogCacheSeconds);
        if (current is not null && IsFresh(current, ttl))
        {
            return current;
        }

        if (current is not null && ttl > TimeSpan.Zero)
        {
            RefreshInBackground(ttl);
            return current;
        }

        var previous = ttl > TimeSpan.Zero ? _lastLoaded : null;
        if (previous is not null && _loadFailed)
        {
            RefreshInBackground(ttl);
            return previous;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LoadWait);
        try
        {
            await _lock.WaitAsync(limit.Token);
            try
            {
                current = _snapshot;
                return current is not null && IsFresh(current, ttl) ? current : await LoadAndCacheAsync(limit.Token);
            }
            finally
            {
                _lock.Release();
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && (limit.IsCancellationRequested || StoreOutage.IsOutage(ex)))
        {
            if (previous is not null)
            {
                _loadFailed = true;
                LogServingPrevious(_logger, ex.GetType().Name);
            }

            if (ttl > TimeSpan.Zero)
            {
                RefreshInBackground(ttl); // has longer than a request, so also a slow first load gets done
            }

            return previous ?? throw new StoreUnavailableException("The configuration cannot be loaded.", ex);
        }
    }

    /// <summary>A TTL of 0 never serves from cache, even if the wall clock steps backwards (age below zero).</summary>
    private bool IsFresh(CatalogSnapshot snapshot, TimeSpan ttl) =>
        ttl > TimeSpan.Zero && _time.GetUtcNow() - snapshot.LoadedAt < ttl;

    private async Task<CatalogSnapshot> LoadAndCacheAsync(CancellationToken cancellationToken)
    {
        var generation = Volatile.Read(ref _generation);
        var loaded = await LoadAsync(cancellationToken);
        _lastLoaded = loaded;
        _loadFailed = false;
        if (generation == Volatile.Read(ref _generation))
        {
            _snapshot = loaded;
        }

        return loaded;
    }

    private void RefreshInBackground(TimeSpan ttl)
    {
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _lock.WaitAsync();
                try
                {
                    if (_snapshot is not { } current || _time.GetUtcNow() - current.LoadedAt >= ttl)
                    {
                        using var limit = new CancellationTokenSource(RefreshLimit);
                        await LoadAndCacheAsync(limit.Token);
                    }
                }
                finally
                {
                    _lock.Release();
                }
            }
            catch (Exception ex)
            {
                // Keep serving the previous snapshot; the next request after the pause tries again.
                LogRefreshFailed(_logger, ex);
                await Task.Delay(RetryPause);
            }
            finally
            {
                Volatile.Write(ref _refreshing, 0);
            }
        });
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The changed configuration cannot be loaded ({ExceptionType}); serving the one from before the change until it can")]
    private static partial void LogServingPrevious(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background catalogue refresh failed; serving the previous snapshot")]
    private static partial void LogRefreshFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model or route name '{Name}' differs only in case from another one and is ignored; rename it in the admin UI")]
    private static partial void LogDuplicateName(ILogger logger, string name);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Routing rule '{Rule}' ({RuleId}) is ignored: {Error}")]
    private static partial void LogRuleIgnored(ILogger logger, string rule, Guid ruleId, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Personal data filter '{Filter}' is ignored: {Error}")]
    private static partial void LogFilterIgnored(ILogger logger, string filter, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rerank model '{Model}' of provider '{Provider}' has no request address (no publisher, or an address off the provider's resource) and is not routed; set it in the admin UI")]
    private static partial void LogRerankWithoutAddress(ILogger logger, string model, string provider);

    /// <summary>The rows a snapshot is built from, read together (<see cref="ReadRowsAsync"/>).</summary>
    internal sealed record CatalogRows(
        List<ProviderAccount> Providers, List<RouteAlias> Routes, List<Budget> Budgets, List<RoutingRule> Rules,
        Dictionary<Guid, Guid> Replacements, GatewaySettings Settings, string? OrganisationName, string? OidcAuthority);

    /// <summary>What tells two views of one provider apart.</summary>
    private readonly record struct ViewKey(ProviderType Type, string BaseUrl, ProviderAuthMode AuthMode, ProviderCapabilities Capabilities, DataResidency Residency);

    /// <summary>
    /// Every read of a snapshot in one REPEATABLE READ transaction, so Postgres answers them all from one database
    /// snapshot. Without it, the split query's statements (providers, deployments, prices) could see a deployment
    /// committed between them, and EF would stitch the prices onto the wrong deployments: the models after it lost their
    /// prices (and cost 0) until the next reload.
    /// </summary>
    internal static Task<CatalogRows> ReadRowsAsync(GatewayDbContext db, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var rows = new CatalogRows(
                await db.ProviderAccounts.AsNoTracking().Include(p => p.Deployments).ThenInclude(d => d.Prices).AsSplitQuery().ToListAsync(ct),
                await db.RouteAliases.AsNoTracking().Include(r => r.Targets).ToListAsync(ct),
                await db.Budgets.AsNoTracking().Where(b => b.IsActive).ToListAsync(ct),
                await db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct),
                await db.KeyRotationMapAsync(ct),
                await db.Settings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new GatewaySettings(),
                await db.Branding.AsNoTracking().Select(b => b.OrganisationName).FirstOrDefaultAsync(ct),
                await db.SignInSettings.AsNoTracking().Select(s => s.Authority).FirstOrDefaultAsync(ct));
            await transaction.CommitAsync(ct);
            return rows;
        }, cancellationToken);

    private async Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var (providers, routes, budgets, ruleEntities, replacements, settings, organisationName, oidcAuthority) =
            await ReadRowsAsync(db, cancellationToken);
        var now = _time.GetUtcNow();

        // Wire navigation properties across the separately loaded graphs.
        var deployments = new Dictionary<Guid, ModelDeployment>();
        var views = new Dictionary<ViewKey, ProviderAccount>();
        foreach (var provider in providers)
        {
            // A Foundry provider keeps the project endpoint the admin entered (it names the project for discovery);
            // requests go to the resource's /openai/v1. Its Claude deployments are served only by the Anthropic API and its
            // rerankers by their publisher's API, so they get a view of the provider; a deployment with a residency of its
            // own gets one with that residency. Routing, the ceiling and /v1/models then read the deployment's provider as
            // they always did. Derived once per snapshot, never per request; deployments that look the same share a view.
            provider.BaseUrl = FoundryEndpoint.RequestBaseUrl(provider.Type, provider.BaseUrl);
            views.Clear();
            foreach (var deployment in provider.Deployments)
            {
                var routed = FoundryEndpoint.Routed(provider, deployment);
                if (!ReferenceEquals(routed, provider))
                {
                    var key = new ViewKey(routed.Type, routed.BaseUrl, routed.AuthMode, routed.Capabilities, routed.Residency);
                    routed = views.TryGetValue(key, out var shared) ? shared : views[key] = routed;
                }

                if (FoundryEndpoint.IsRerank(provider, deployment) && !routed.Supports(GatewayEndpoint.Rerank))
                {
                    LogRerankWithoutAddress(_logger, deployment.Name, provider.Name);
                }

                deployment.ProviderAccount = routed;
                deployments[deployment.Id] = deployment;
            }
        }

        foreach (var route in routes)
        {
            foreach (var target in route.Targets)
            {
                target.ModelDeployment = deployments.GetValueOrDefault(target.ModelDeploymentId);
            }

            route.Targets.RemoveAll(t => t.ModelDeployment is null);
        }

        // Compile rules once per snapshot. An invalid rule is skipped (and reported) rather than failing the catalogue.
        var (rules, ruleErrors) = RoutingRuleSet.Build(ruleEntities.Select(r => r.ToDefinition()));
        foreach (var error in ruleErrors)
        {
            LogRuleIgnored(_logger, error.RuleName, error.RuleId, error.Message);
        }

        var filters = PiiFilterSet.Create(settings.PiiFilters, settings.PiiExceptions, _piiFilters);
        if (!ReferenceEquals(filters, _piiFilters))
        {
            foreach (var (name, error) in filters.Ignored)
            {
                LogFilterIgnored(_logger, name, error);
            }

            _piiFilters = filters;
        }

        var snapshot = new CatalogSnapshot(providers, routes, budgets, now, replacements, rules, ruleErrors,
            trustedProxies: [.. NetworkRanges.ParseValid(settings.TrustedProxies)],
            logAllRequestsUntil: settings.LogAllRequests ? settings.LogAllRequestsUntil ?? DateTimeOffset.MaxValue : null,
            organisationName: organisationName,
            oidcAuthority: oidcAuthority,
            piiFilters: _piiFilters);
        foreach (var name in snapshot.DuplicateNames)
        {
            LogDuplicateName(_logger, name);
        }

        return snapshot;
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _lock.Dispose();
    }
}

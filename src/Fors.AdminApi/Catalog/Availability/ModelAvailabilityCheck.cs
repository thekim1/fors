using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Catalog.Discovery;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>
/// The nightly check of docs/model-availability.md: reads every listable provider's model list, records it as
/// <i>Discover models</i> does (retirement dates too), and disables unlisted models for providers that turned that on. Several admin API
/// instances may run it; a database advisory lock lets one of them do a run.
/// </summary>
public sealed partial class ModelAvailabilityCheck(
    IServiceScopeFactory scopes, IHttpClientFactory clients, CredentialProtector protector, IHostEnvironment environment,
    GdmCatalogService gdmCatalog, IOptions<AdminOptions> options, TimeProvider time, ILogger<ModelAvailabilityCheck> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(5);

    // Any constant shared by every instance; the key of the transaction-scoped advisory lock.
    private const long LockKey = 0x666f_7273_6d6f_646c; // "forsmodl"

    private readonly SemaphoreSlim _trigger = new(0, 1);
    private int _running;
    private DateTimeOffset? _lastRunAt;
    private DateTimeOffset? _nextRunAt;
    private RunResult _result = new(0, 0, 0, 0);
    private string? _error;

    private sealed record RunResult(int Checked, int Failed, int NewlyUnlisted, int Disabled);

    public bool Enabled => options.Value.CheckModelAvailability;

    public async Task<ModelAvailabilityStatusDto> StatusAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AdminContext>();
        var providers = await ctx.Db.ProviderAccounts.AsNoTracking().OrderBy(p => p.Name)
            .Select(p => new ProviderModelCheckDto(p.Id, p.Name, p.ModelsCheckedAt, p.ModelsCheckError)).ToArrayAsync(ct);
        return new ModelAvailabilityStatusDto(
            Enabled, _lastRunAt, _result.Checked, _result.Failed, _result.NewlyUnlisted, _result.Disabled, _error,
            Enabled ? _nextRunAt : null, Volatile.Read(ref _running) == 1, providers);
    }

    /// <summary>Starts a run now unless one is running or already requested.</summary>
    public bool TryTrigger()
    {
        if (!Enabled || Volatile.Read(ref _running) == 1)
        {
            return false;
        }

        try
        {
            _trigger.Release();
            return true;
        }
        catch (SemaphoreFullException)
        {
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            return;
        }

        var wait = FirstRunDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            _nextRunAt = time.GetUtcNow() + wait;
            try
            {
                await _trigger.WaitAsync(wait, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunOnceAsync(stoppingToken);
            wait = Interval;
        }
    }

    /// <summary>One run; never throws except on shutdown. Returns the models that became unlisted.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return 0;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var ctx = scope.ServiceProvider.GetRequiredService<AdminContext>();
            try
            {
                var result = await ApplyAsync(ctx, cancellationToken);
                if (result.Disabled > 0)
                {
                    await ctx.PublishAsync([InvalidationKind.Config], cancellationToken);
                }
                LogRun(logger, result.Checked, result.Failed, result.NewlyUnlisted, result.Disabled);
                Finish(result, null);
                return result.NewlyUnlisted;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Shown in the admin UI: the type and SQL state only, never a message that could hold connection details.
                LogRunFailed(logger, ex);
                Finish(new RunResult(0, 0, 0, 0), ex is DbException { SqlState: { } state } ? $"{ex.GetType().Name} (SQL state {state})" : ex.GetType().Name);
                return 0;
            }
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private void Finish(RunResult result, string? error)
    {
        _lastRunAt = time.GetUtcNow();
        _result = result;
        _error = error;
    }

    /// <summary>
    /// Lists the providers one at a time and records each, then disables what may be disabled, all in one transaction under
    /// the lock, so two instances never check at once.
    /// </summary>
    private async Task<RunResult> ApplyAsync(AdminContext ctx, CancellationToken ct) =>
        await ctx.Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            ctx.Db.ChangeTracker.Clear();
            await using var transaction = await ctx.Db.Database.BeginTransactionAsync(ct);
            if (!await ctx.Db.Database.SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock({LockKey}) AS "Value" """).SingleAsync(ct))
            {
                return new RunResult(0, 0, 0, 0); // another instance is checking right now
            }

            var providers = await ctx.Db.ProviderAccounts.Include(p => p.Deployments)
                .Where(p => p.IsEnabled && p.Deployments.Any()).OrderBy(p => p.Name).ToListAsync(ct);
            var http = clients.CreateClient(ModelDiscovery.HttpClientName);
            int checkedCount = 0, failed = 0, unlisted = 0;
            foreach (var provider in providers.Where(p => ModelDiscovery.CanList(p.Type)))
            {
                ModelListing? listing = null;
                string? error = null;
                GdmCatalog? gdm = null;
                try
                {
                    gdm = provider.Type == ProviderType.Gdm ? await gdmCatalog.GetAsync(ct) : null; // its last known catalogue when it cannot be read
                    listing = await ModelDiscovery.ListAsync(provider, http, protector, requireHttps: environment.IsProduction(), ct);
                }
                catch (ApiFaultException fault)
                {
                    error = fault.Message;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // An undecryptable credential or an unexpected answer: one provider must not stop the others.
                    error = $"The model list could not be read ({ex.GetType().Name}).";
                }

                unlisted += ModelAvailabilityService.Record(ctx.Db, provider, listing, error, ModelAvailabilityService.SystemActor, time.GetUtcNow(), gdm);
                if (listing is { IsConclusive: true })
                {
                    checkedCount++;
                }
                else
                {
                    failed++;
                    LogProviderFailed(logger, provider.Name, provider.ModelsCheckError);
                }
            }

            await ctx.Db.SaveChangesAsync(ct);
            var disabled = await ModelAvailabilityService.DisableUnlistedAsync(ctx.Db, time.GetUtcNow(), ct);
            await ctx.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new RunResult(checkedCount, failed, unlisted, disabled);
        });

    public override void Dispose()
    {
        _trigger.Dispose();
        base.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Model availability check: {Checked} providers listed, {Failed} could not be read, {Unlisted} models no longer offered, {Disabled} disabled")]
    private static partial void LogRun(ILogger logger, int @checked, int failed, int unlisted, int disabled);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model availability check could not read the model list of provider {Provider}: {Reason}")]
    private static partial void LogProviderFailed(ILogger logger, string provider, string? reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Model availability check failed; no model changed")]
    private static partial void LogRunFailed(ILogger logger, Exception ex);
}

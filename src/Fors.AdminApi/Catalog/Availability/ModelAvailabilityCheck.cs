using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Fors.AdminApi.Catalog.Discovery;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Common;
using Fors.AdminApi.Common.Jobs;
using Fors.Domain;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Catalog.Availability;

/// <summary>The figures of one run of <see cref="ModelAvailabilityCheck"/>.</summary>
public readonly record struct ModelAvailabilityRun(int Checked, int Failed, int NewlyUnlisted, int Disabled);

/// <summary>
/// The daily check of docs/model-availability.md: reads every listable provider's model list, records it as
/// <i>Discover models</i> does (retirement dates too), and disables unlisted models for providers that turned that on. Several admin API
/// instances may run it; a database advisory lock lets one of them do a run.
/// </summary>
public sealed partial class ModelAvailabilityCheck(
    IServiceScopeFactory scopes, IHttpClientFactory clients, CredentialProtector protector, IHostEnvironment environment,
    GdmCatalogService gdmCatalog, IOptions<AdminOptions> options, TimeProvider time, ILogger<ModelAvailabilityCheck> logger)
    : DailyJob<ModelAvailabilityRun>(scopes, time, logger, firstRunDelay: TimeSpan.FromMinutes(5))
{
    private const long LockKey = 0x666f_7273_6d6f_646c; // "forsmodl"

    public override bool Enabled => options.Value.CheckModelAvailability;

    public async Task<ModelAvailabilityStatusDto> StatusAsync(AdminContext ctx, CancellationToken ct)
    {
        var providers = await ctx.Db.ProviderAccounts.AsNoTracking().OrderBy(p => p.Name)
            .Select(p => new ProviderModelCheckDto(p.Id, p.Name, p.ModelsCheckedAt, p.ModelsCheckError)).ToArrayAsync(ct);
        return new ModelAvailabilityStatusDto(
            Enabled, LastRunAt, LastResult.Checked, LastResult.Failed, LastResult.NewlyUnlisted, LastResult.Disabled, LastError, NextRunAt, IsRunning, providers, LastRunElsewhere);
    }

    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var ctx = services.GetRequiredService<AdminContext>();
        if (await InOneInstanceAsync(ctx, LockKey, () => CheckAsync(ctx, ct), ct) is not { } result)
        {
            FinishElsewhere();
            return;
        }

        if (result.Disabled > 0)
        {
            await ctx.PublishAsync([InvalidationKind.Config], ct);
        }

        LogRun(logger, result.Checked, result.Failed, result.NewlyUnlisted, result.Disabled);
        Finish(result);
    }

    /// <summary>Lists the providers one at a time and records each, then disables what may be disabled.</summary>
    private async Task<ModelAvailabilityRun> CheckAsync(AdminContext ctx, CancellationToken ct)
    {
        var providers = await ctx.Db.ProviderAccounts.Include(p => p.Deployments)
            .Where(p => p.IsEnabled && p.Deployments.Any()).OrderBy(p => p.Name).ToListAsync(ct);
        var http = clients.CreateClient(ModelDiscovery.HttpClientName);
        int checkedCount = 0, failed = 0, unlisted = 0;
        foreach (var provider in providers.Where(p => ModelDiscovery.TellsAvailability(p.Type)))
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
            catch (Exception ex) when (!IsShutdown(ex, ct))
            {
                // An undecryptable credential or an unexpected answer: one provider must not stop the others.
                error = $"The model list could not be read ({ex.GetType().Name}).";
            }

            unlisted += ModelAvailabilityService.Record(ctx.Db, provider, listing, error, ModelAvailabilityService.SystemActor, Now, gdm);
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

        await ctx.SaveObservedAsync(ct); // reading the lists takes a while
        var disabled = await ModelAvailabilityService.DisableUnlistedAsync(ctx.Db, Now, ct);
        await ctx.Db.SaveChangesAsync(ct);
        return new ModelAvailabilityRun(checkedCount, failed, unlisted, disabled);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Model availability check: {Checked} providers listed, {Failed} could not be read, {Unlisted} models no longer offered, {Disabled} disabled")]
    private static partial void LogRun(ILogger logger, int @checked, int failed, int unlisted, int disabled);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model availability check could not read the model list of provider {Provider}: {Reason}")]
    private static partial void LogProviderFailed(ILogger logger, string provider, string? reason);
}

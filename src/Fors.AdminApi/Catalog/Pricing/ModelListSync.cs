using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Common;
using Fors.AdminApi.Common.Jobs;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Catalog.Pricing;

/// <summary>
/// The daily models.dev update. <c>Enabled</c>: <c>Admin:AutoUpdatePrices</c> is on and a list is set. <c>LastRunAt</c>,
/// <c>Followed</c>, <c>Updated</c>, <c>Enriched</c> and <c>Error</c> describe this admin API instance's last run (null before the first).
/// </summary>
/// <param name="Enabled">Admin:AutoUpdatePrices is on and a price list is set (Admin:PriceListUrl).</param>
/// <param name="Followed">Unlocked models found in the price list at the last run.</param>
/// <param name="Updated">Prices added at the last run.</param>
/// <param name="Enriched">Models whose empty description, capabilities or context window were filled at the last run.</param>
/// <param name="GdmCatalogUrl">GDM's public catalogue, when configured; prices need gdmSekPerUsd.</param>
/// <param name="RiksbankRateUrl">Riksbanken's SEK/USD rate for GDM providers that use it; null when Admin:RiksbankRateUrl is empty.</param>
/// <param name="RiksbankRateDate">The banking day of the rate, yyyy-mm-dd.</param>
/// <param name="RanElsewhere">Another admin API instance did the last run, so this one has no figures of it.</param>
public sealed record ModelListSyncDto(
    bool Enabled, string? PriceListUrl, DateTimeOffset? LastRunAt, int Followed, int Updated, int Enriched, string? Error,
    DateTimeOffset? NextRunAt, bool Running,
    string? GdmCatalogUrl = null, DateTimeOffset? GdmCatalogLoadedAt = null, string? GdmCatalogError = null, decimal? GdmSekPerUsd = null,
    string? RiksbankRateUrl = null, decimal? RiksbankSekPerUsd = null, DateOnly? RiksbankRateDate = null, string? RiksbankRateError = null, bool RanElsewhere = false);

/// <summary>The figures of one run of <see cref="ModelListSync"/>.</summary>
public readonly record struct ModelListRun(int Followed, int Updated, int Enriched);

/// <summary>
/// Once a day, adds the models.dev list price to the price history of every model that follows it (<see cref="PriceMode.List"/>)
/// when it changed, gives an Azure deployment without any price the list price, and fills an empty description, capability
/// tags and context window of any listed model. A new price
/// applies from the time of the check; earlier usage keeps its price. Several admin API instances may run it at the same
/// time: a database advisory lock lets one of them do it.
/// </summary>
public sealed partial class ModelListSync(IServiceScopeFactory scopes, ModelListService list, GdmCatalogService gdm, RiksbankExchangeRateService riksbank,
    TimeProvider time, ILogger<ModelListSync> logger)
    : DailyJob<ModelListRun>(scopes, time, logger, firstRunDelay: TimeSpan.FromMinutes(2))
{
    /// <summary>Written to the audit log as the one who changed the price or details.</summary>
    public const string Actor = "system:price-list";

    private const long LockKey = 0x756d_6570_7269_6365; // "umeprice"

    public override bool Enabled => list.UpdatesPrices;

    public ModelListSyncDto Status() => new(
        Enabled, list.Enabled ? list.Url : null, LastRunAt, LastResult.Followed, LastResult.Updated, LastResult.Enriched, LastError,
        NextRunAt, IsRunning,
        gdm.Enabled ? gdm.Url : null, gdm.LoadedAt, gdm.LastError, gdm.SekPerUsd,
        riksbank.Enabled ? riksbank.Url : null, riksbank.Current?.SekPerUsd, riksbank.Current?.Date, riksbank.LastError, LastRunElsewhere);

    /// <summary>One run with a freshly downloaded list.</summary>
    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var ctx = services.GetRequiredService<AdminContext>();
        await CheckRiksbankInUseAsync(ctx, ct);
        var models = await list.GetAsync(ct, reload: true);
        if (list.LastError is { } listError)
        {
            Finish(default, listError);
            return;
        }

        if (await InOneInstanceAsync(ctx, LockKey, () => ApplyAsync(ctx, models, ct), ct) is not { } result)
        {
            FinishElsewhere();
            return;
        }

        if (result.Updated + result.Enriched > 0)
        {
            await ctx.PublishAsync([InvalidationKind.Config], ct);
        }

        LogRun(logger, result.Followed, result.Updated, result.Enriched);
        Finish(result);
    }

    /// <summary>Riksbanken is asked for its rate only while a GDM provider uses it; a failed check leaves the last answer.</summary>
    private async Task CheckRiksbankInUseAsync(AdminContext ctx, CancellationToken ct)
    {
        try
        {
            riksbank.InUse = await ctx.Db.ProviderAccounts.AnyAsync(p => p.Type == ProviderType.Gdm && p.RiksbankExchangeRate, ct);
        }
        catch (Exception ex) when (!IsShutdown(ex, ct))
        {
            LogRiksbankCheckFailed(logger, ex);
        }
    }

    /// <summary>Adds the changed list prices and fills empty details, each with an audit entry.</summary>
    private static async Task<ModelListRun> ApplyAsync(AdminContext ctx, ModelList models, CancellationToken ct)
    {
        var now = ctx.Now;
        var deployments = await ctx.Db.ModelDeployments.Include(m => m.ProviderAccount).Include(m => m.Prices).OrderBy(m => m.Name).ToListAsync(ct);
        int followed = 0, updated = 0, enriched = 0;
        foreach (var m in deployments)
        {
            if (models.Find(m) is not { } listed)
            {
                continue;
            }

            var before = ModelAudit.Of(m);
            if (ModelList.Enrich(m, listed))
            {
                Audit(ctx, now, AuditActions.Update, m.Id, before, ModelAudit.Of(m));
                enriched++;
            }

            if (models.FillsMissingPrice(m, updatesOn: true))
            {
                AddPrice(ctx, now, m, null, ModelList.Changed(null, listed.Price!)!, listed);
                updated++;
                continue;
            }

            if (models.Mode(m, updatesOn: true) != PriceMode.List)
            {
                continue;
            }

            followed++;
            // A price set for the future stands until then; the list is checked again after it.
            if (m.Prices.Any(p => p.EffectiveFrom > now))
            {
                continue;
            }

            var current = m.PriceAt(now);
            if (ModelList.Changed(current, listed.Price!, listed.PriceTolerance) is not { } next)
            {
                continue;
            }

            AddPrice(ctx, now, m, current, next, listed);
            updated++;
        }

        await ctx.Db.SaveChangesAsync(ct);
        return new ModelListRun(followed, updated, enriched);
    }

    private static void AddPrice(AdminContext ctx, DateTimeOffset now, ModelDeployment m, ModelPrice? current, ModelPrice next, ListModel listed)
    {
        next.ModelDeploymentId = m.Id;
        next.EffectiveFrom = now;
        next.Source = listed.SourceLabel;
        ctx.Db.ModelPrices.Add(next);
        Audit(ctx, now, AuditActions.Price, m.Id, current is null ? null : PriceDto.Of(current), PriceDto.Of(next));
    }

    private static void Audit(AdminContext ctx, DateTimeOffset now, string action, Guid model, object? before, object after) =>
        ctx.Db.AuditLog.Add(new AuditLogEntry
        {
            Timestamp = now, Actor = Actor, Action = action, EntityType = AuditEntities.Model, EntityId = model.ToString(),
            Details = JsonSerializer.Serialize(new AuditDetails(before, after), AuditJson.Options),
        });

    [LoggerMessage(Level = LogLevel.Information, Message = "Model list update: {Followed} models follow the list price, {Updated} prices updated, {Enriched} models given details")]
    private static partial void LogRun(ILogger logger, int followed, int updated, int enriched);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check whether a GDM provider uses Riksbanken's rate")]
    private static partial void LogRiksbankCheckFailed(ILogger logger, Exception ex);
}

using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.Reports;

/// <summary>
/// Fills in the cost of requests that were recorded as free because their model had no price yet. The cost is calculated
/// as the gateway does (<see cref="CostCalculator"/>), at the price that applied at the time or, before the model's first
/// price, at that first price. A cost that is not 0 is never changed: the database function <c>fors_fill_missing_costs</c>,
/// the only way the admin role can write to usage records, refuses it.
/// </summary>
public sealed class MissingCostService(AdminContext ctx)
{
    /// <summary>Requests filled in per call, in one transaction; the answer says when there are more.</summary>
    internal const int MaxPerRun = 50_000;

    private const int BatchSize = 5_000;
    private const int MaxModels = 500;

    /// <summary>
    /// Endpoints left out: counting tokens is free, and a live session may have used two models with a price each, of
    /// which its record names one.
    /// </summary>
    private static readonly GatewayEndpoint[] LeftOut =
        [GatewayEndpoint.AnthropicCountTokens, GatewayEndpoint.Realtime, GatewayEndpoint.RealtimeTranslations, GatewayEndpoint.RealtimeGdm];

    /// <summary>One of everything a price can apply to: a price that makes this free charges for nothing.</summary>
    private static readonly TokenUsage Everything = new(4_000_000, 1_000_000, 2_000_000, 60, 1_000_000, 1_000_000, 1, 1_000_000, 1, 1);

    public async Task<MissingCostsDto> PreviewAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var (start, end) = await RangeAsync(from, to, ct);
        var models = await ModelsAsync(null, ct);
        var totals = new Dictionary<Guid, (long Requests, long BeforeFirstPrice, decimal Cost)>();
        await foreach (var batch in BatchesAsync(models, start, end, ct))
        {
            foreach (var row in batch)
            {
                var t = totals.GetValueOrDefault(row.Model);
                totals[row.Model] = (t.Requests + 1, t.BeforeFirstPrice + (row.BeforeFirstPrice ? 1 : 0), t.Cost + row.Cost);
            }
        }

        return new MissingCostsDto(start, end, [.. totals
            .Select(t => new MissingCostModelDto(t.Key, models[t.Key].Name, models[t.Key].ProviderAccount!.Name, t.Value.Requests, t.Value.BeforeFirstPrice, t.Value.Cost))
            .OrderByDescending(m => m.CostUsd).ThenBy(m => m.Model, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>Fills in at most <see cref="MaxPerRun"/> costs and writes the audit entry in the same transaction.</summary>
    public async Task<MissingCostsFilledDto> FillAsync(MissingCostsRequest input, CancellationToken ct)
    {
        if (input.ModelIds is not { Count: > 0 and <= MaxModels })
        {
            throw new ApiFaultException(400, $"Choose 1 to {MaxModels} models.");
        }

        var (start, end) = await RangeAsync(input.From, input.To, ct);
        var models = await ModelsAsync(input.ModelIds, ct);
        return await ctx.Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            ctx.Db.ChangeTracker.Clear();
            await using var transaction = await ctx.Db.Database.BeginTransactionAsync(ct);
            long filled = 0;
            var cost = 0m;
            var more = false;
            await foreach (var batch in BatchesAsync(models, start, end, ct))
            {
                if (filled >= MaxPerRun)
                {
                    more = true;
                    break;
                }

                var ids = batch.Select(r => r.Id).ToArray();
                var costs = batch.Select(r => r.Cost).ToArray();
                // Only the rows it changed come back: another admin may have filled some in, or retention removed them.
                var changed = (await ctx.Db.Database.SqlQuery<long>($"""SELECT fors_fill_missing_costs({ids}, {costs}) AS "Value" """).ToListAsync(ct)).ToHashSet();
                filled += changed.Count;
                cost += batch.Where(r => changed.Contains(r.Id)).Sum(r => r.Cost);
            }

            if (filled > 0)
            {
                ctx.StageAudit(AuditActions.Price, AuditEntities.Usage, "missing-costs", null,
                    new MissingCostsAudit(start, end, [.. models.Values.Select(m => m.Name).Order(StringComparer.OrdinalIgnoreCase)], filled, cost));
                await ctx.Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return new MissingCostsFilledDto(filled, cost, more);
        });
    }

    /// <summary>The period, from the oldest kept usage record on: the monthly totals before it cannot be recalculated.</summary>
    private async Task<(DateTimeOffset From, DateTimeOffset To)> RangeAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var (start, end) = ReportQuery.Range(from, to, ctx.Now);
        return (await ctx.Db.UsageRetainedFromAsync(ct) is { } kept && kept > start ? (kept < end ? kept : end) : start, end);
    }

    /// <summary>Models with a price already in effect that charges for something, by id. Planned prices do not count.</summary>
    private async Task<Dictionary<Guid, ModelDeployment>> ModelsAsync(IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        var now = ctx.Now;
        var query = ctx.Db.ModelDeployments.AsNoTracking().Include(m => m.ProviderAccount).Include(m => m.Prices.Where(p => p.EffectiveFrom <= now)).AsQueryable();
        if (ids is not null)
        {
            var wanted = ids.Distinct().ToArray();
            query = query.Where(m => wanted.Contains(m.Id));
        }

        return (await query.ToListAsync(ct)).Where(m => m.Prices.Any(p => CostCalculator.Calculate(Everything, p) > 0)).ToDictionary(m => m.Id);
    }

    /// <summary>Free requests that would have cost something, oldest first, in batches read by key so a long period never sits in memory.</summary>
    private async IAsyncEnumerable<List<PricedRow>> BatchesAsync(Dictionary<Guid, ModelDeployment> models, DateTimeOffset from, DateTimeOffset to,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (models.Count == 0)
        {
            yield break;
        }

        var ids = models.Keys.ToArray();
        var (after, afterId) = (from, 0L);
        while (true)
        {
            var rows = await ctx.Db.UsageRecords.AsNoTracking()
                .Where(u => u.Timestamp >= after && u.Timestamp < to && (u.Timestamp > after || u.Id > afterId)
                    && u.CostUsd == 0 && u.ModelDeploymentId != null && ids.Contains(u.ModelDeploymentId.Value) && !LeftOut.Contains(u.Endpoint))
                .OrderBy(u => u.Timestamp).ThenBy(u => u.Id).Take(BatchSize)
                .Select(u => new
                {
                    u.Id, u.Timestamp, Model = u.ModelDeploymentId!.Value,
                    Usage = new TokenUsage(u.InputTokens, u.CachedInputTokens, u.OutputTokens, u.AudioSeconds, u.AudioInputTokens, u.AudioOutputTokens,
                        u.Images, u.CacheWriteInputTokens, u.Pages, u.Megapixels, u.ReasoningTokens),
                }).ToListAsync(ct);
            var priced = new List<PricedRow>(rows.Count);
            foreach (var row in rows)
            {
                var model = models[row.Model];
                var then = model.PriceAt(row.Timestamp);
                // Rounded as the gateway rounds a recorded cost.
                var cost = decimal.Round(CostCalculator.Calculate(row.Usage, then ?? model.Prices.MinBy(p => p.EffectiveFrom)), 6);
                if (cost > 0)
                {
                    priced.Add(new PricedRow(row.Id, row.Model, cost, then is null));
                }
            }

            if (priced.Count > 0)
            {
                yield return priced;
            }

            if (rows.Count < BatchSize)
            {
                yield break;
            }

            (after, afterId) = (rows[^1].Timestamp, rows[^1].Id);
        }
    }

    private readonly record struct PricedRow(long Id, Guid Model, decimal Cost, bool BeforeFirstPrice);
}

/// <summary>What an admin filled in (audit log).</summary>
public sealed record MissingCostsAudit(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<string> Models, long Requests, decimal CostUsd);

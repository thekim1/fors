using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Routing;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.RoutingRules;

/// <summary>What happens to a team's or department's routing rules when it is deleted (the <c>routingRules</c> query value).</summary>
public enum ScopedRulesChoice
{
    /// <summary>Delete the rules with it.</summary>
    Delete,

    /// <summary>Keep the rules, disabled, until they are reassigned (they often belong to a service, not to the organisation).</summary>
    Deactivate,
}

/// <summary>
/// Administration of routing rules: reading and changing them. <see cref="RoutingRuleValidator"/> says what stops a rule from being saved,
/// <see cref="RoutingRuleTester"/> tries rules out and <see cref="RoutingRuleImporter"/> takes them from a document. See docs/routing-rules.md.
/// </summary>
public sealed class RoutingRuleService(AdminContext ctx, OwnerScopeResolver owners, RoutingRuleValidator validator)
{
    public const string ScopedRulesCode = "routing_rules_scoped";

    // ---- reads -------------------------------------------------------------------------------------------

    public async Task<List<RuleView>> ListAsync(RoutingScope? scope, Guid? scopeId, bool? orphaned, CancellationToken ct)
    {
        var query = ctx.Db.RoutingRules.Include(r => r.Targets).AsQueryable();
        if (scope is { } s) { query = query.Where(r => r.Scope == s); }
        if (scopeId is { } id) { query = query.Where(r => r.ScopeIds.Contains(id)); }
        var list = (await query.ToListAsync(ct))
            .OrderBy(r => (int)r.Scope).ThenBy(r => r.Priority).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id).ToList();
        return [.. (await ViewsAsync(list, ct)).Where(r => orphaned is not { } o || r.IsOrphaned == o)];
    }

    public async Task<RuleView> GetAsync(Guid id, CancellationToken ct) => await ViewAsync(await FindAsync(id, ct), ct);

    // ---- writes ------------------------------------------------------------------------------------------

    public Task<RuleView> CreateAsync(RoutingRuleRequest input, CancellationToken ct) => ctx.ChangeNamesAsync(async () =>
    {
        var rule = new RoutingRule { Name = input.Name.Trim(), CreatedAt = ctx.Now, UpdatedAt = ctx.Now };
        await ApplyRequestAsync(rule, input, isNew: true, ct);
        ctx.Db.RoutingRules.Add(rule);
        await ctx.SaveAsync(AuditActions.Create, AuditEntities.RoutingRule, rule.Id, null, RoutingRuleAudit.Of(rule), InvalidationKind.Config, ct);
        return await ViewAsync(rule, ct);
    }, ct);

    public Task<RuleView> UpdateAsync(Guid id, RoutingRuleRequest input, CancellationToken ct) => ctx.ChangeNamesAsync(async () =>
    {
        var rule = await FindAsync(id, ct);
        await ctx.EnsureUnchangedAsync(rule.Version, input.Version, AuditEntities.RoutingRule, id, ct);
        var before = RoutingRuleAudit.Of(rule);
        await ApplyRequestAsync(rule, input, isNew: false, ct);
        await ctx.SaveAsync(AuditActions.Update, AuditEntities.RoutingRule, id, before, RoutingRuleAudit.Of(rule), InvalidationKind.Config, ct);
        return await ViewAsync(rule, ct);
    }, ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var rule = await FindAsync(id, ct);
        ctx.Db.RoutingRules.Remove(rule);
        await ctx.SaveAsync(AuditActions.Delete, AuditEntities.RoutingRule, id, RoutingRuleAudit.Of(rule), null, InvalidationKind.Config, ct);
    }

    /// <summary>
    /// Attaches a rule (typically one deactivated when its last team or department was removed) to new owners. Every owner
    /// must exist; enabling also requires the rule's models to exist.
    /// </summary>
    public Task<RuleView> ReassignAsync(Guid id, RoutingRuleReassignRequest input, CancellationToken ct) => ctx.ChangeNamesAsync(async () =>
    {
        var rule = await FindAsync(id, ct);
        var ids = RuleInput.Owners(input.ScopeIds);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        await validator.CheckOwnersAsync(input.Scope, ids, unchanged: [], requireOwner: true, errors, ct);
        if (input.Enable)
        {
            RoutingRuleValidator.AddModelProblems(RuleInput.Of(rule) with { Scope = input.Scope, ScopeIds = ids, IsEnabled = true }, rule.Id, (await ModelNames.LoadAsync(ctx.Db, ct)).IsKnown, errors);
        }

        if (errors.Count > 0) { throw ApiFaultException.Validation(errors); }
        await validator.EnsureNameFreeAsync(rule.Name, input.Scope, ids, rule.Id, ct);

        var before = RoutingRuleAudit.Of(rule);
        rule.Scope = input.Scope;
        rule.ScopeIds = [.. ids];
        rule.IsEnabled = input.Enable;
        rule.IsTemplate = false;
        rule.UpdatedAt = ctx.Now;
        await ctx.SaveAsync(AuditActions.Reassign, AuditEntities.RoutingRule, id, before, RoutingRuleAudit.Of(rule), InvalidationKind.Config, ct);
        return await ViewAsync(rule, ct);
    }, ct);

    /// <summary>
    /// The on/off switch. Enabling checks the stored rule as a save would (owners and models must exist), so a template
    /// whose models are not set up yet stays off with a clear message; an enabled template becomes an ordinary rule.
    /// </summary>
    public Task<RuleView> SetEnabledAsync(Guid id, bool enabled, CancellationToken ct) => ctx.ChangeNamesAsync(async () =>
    {
        var rule = await FindAsync(id, ct);
        if (rule.IsEnabled == enabled)
        {
            return await ViewAsync(rule, ct);
        }

        if (enabled)
        {
            var input = RuleInput.Of(rule) with { IsEnabled = true };
            var errors = await validator.ProblemsAsync(rule.Id, input, unchanged: [], ct);
            if (errors.Count > 0)
            {
                throw new ApiFaultException(400, $"The rule cannot be activated. {string.Join(" ", errors.Values.SelectMany(m => m))}",
                    new Dictionary<string, object?> { ["errors"] = errors });
            }
        }

        var before = RoutingRuleAudit.Of(rule);
        rule.IsEnabled = enabled;
        rule.IsTemplate &= !enabled;
        rule.UpdatedAt = ctx.Now;
        await ctx.SaveAsync(AuditActions.Update, AuditEntities.RoutingRule, id, before, RoutingRuleAudit.Of(rule), InvalidationKind.Config, ct);
        return await ViewAsync(rule, ct);
    }, ct);

    /// <summary>
    /// Sets the evaluation order within one scope (all key rules, all team rules, ...): the listed rules get priorities
    /// 0, 10, 20, ... Rules shared by several owners keep the same relative order for each of them.
    /// </summary>
    public async Task<List<RuleView>> ReorderAsync(RoutingRuleReorderRequest input, CancellationToken ct)
    {
        var ids = input.RuleIds.Distinct().ToArray();
        var list = await ctx.Db.RoutingRules.Include(r => r.Targets)
            .Where(r => ids.Contains(r.Id) && r.Scope == input.Scope).ToListAsync(ct);
        if (list.Count != ids.Length || ids.Length != input.RuleIds.Length)
        {
            throw new ApiFaultException(400, "All rules must exist and belong to the same scope, and each may be given only once.");
        }

        var before = list.OrderBy(r => r.Priority).Select(r => new RulePriorityAudit(r.Id, r.Priority)).ToList();
        for (var i = 0; i < ids.Length; i++)
        {
            var rule = list.Single(r => r.Id == ids[i]);
            rule.Priority = i * 10;
            rule.UpdatedAt = ctx.Now;
        }

        await ctx.SaveAsync(AuditActions.Reorder, AuditEntities.RoutingRule, input.Scope.ToString(), before,
            ids.Select((id, i) => new RulePriorityAudit(id, i * 10)).ToList(), InvalidationKind.Config, ct);
        return [.. (await ViewsAsync(list, ct)).OrderBy(r => r.Priority)];
    }

    // ---- scope removal: ask the user what to do with the rules ------------------------------------------

    /// <summary>
    /// Called when a team or department is about to be deleted. It is removed from every rule shared with other owners
    /// (those rules keep applying to the rest). If it is the only owner of some rules the caller must say what to do with
    /// them (<see cref="ScopedRulesChoice"/>); without a choice the delete fails with 409 and a machine-readable list of
    /// those rules and the choices. The changes are staged and saved with the delete.
    /// </summary>
    public async Task ApplyScopeRemovalAsync(RoutingScope scope, Guid scopeId, string? choice, string what, CancellationToken ct)
    {
        var rules = await ctx.Db.RoutingRules.Include(r => r.Targets).Where(r => r.Scope == scope && r.ScopeIds.Contains(scopeId)).ToListAsync(ct);
        if (rules.Count == 0)
        {
            return;
        }

        var shared = rules.Where(r => r.ScopeIds.Any(id => id != scopeId)).ToList();
        var sole = rules.Except(shared).ToList();
        ScopedRulesChoice parsed = default;
        if (sole.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(choice))
            {
                throw new ApiFaultException(409,
                    $"{what} is the only owner of {sole.Count} routing rule(s). Choose whether the rules are deleted or deactivated until they are linked to a new owner.",
                    new Dictionary<string, object?>
                    {
                        ["code"] = ScopedRulesCode,
                        ["choices"] = EnumQuery.Names<ScopedRulesChoice>(),
                        ["rules"] = sole.OrderBy(r => r.Priority).Select(r => new { r.Id, r.Name, r.IsEnabled }).ToList(),
                    });
            }

            if (!EnumQuery.TryParse(choice, out parsed))
            {
                throw new ApiFaultException(400, $"routingRules must be {string.Join(" or ", EnumQuery.Names<ScopedRulesChoice>().Select(c => $"'{c}'"))}.");
            }
        }

        foreach (var rule in shared)
        {
            var before = RoutingRuleAudit.Of(rule);
            rule.ScopeIds = [.. rule.ScopeIds.Where(id => id != scopeId)];
            rule.UpdatedAt = ctx.Now;
            ctx.StageAudit(AuditActions.Update, AuditEntities.RoutingRule, rule.Id, before,
                new RuleScopeRemovalAudit($"{what} {scope} {scopeId} was deleted; the rule still applies to its other owners", ScopeIds: [.. rule.ScopeIds]));
        }

        foreach (var rule in sole)
        {
            var before = RoutingRuleAudit.Of(rule);
            if (parsed == ScopedRulesChoice.Delete)
            {
                ctx.Db.RoutingRules.Remove(rule);
                ctx.StageAudit(AuditActions.Delete, AuditEntities.RoutingRule, rule.Id, before, new RuleScopeRemovalAudit($"{what} {scope} {scopeId} was deleted"));
            }
            else
            {
                rule.IsEnabled = false;
                rule.ScopeIds = [];
                rule.UpdatedAt = ctx.Now;
                ctx.StageAudit(AuditActions.Deactivate, AuditEntities.RoutingRule, rule.Id, before,
                    new RuleScopeRemovalAudit($"{what} {scope} {scopeId} was deleted; waiting to be linked to a new owner", false, []));
            }
        }
    }

    // ---- integrity: names used by rules cannot disappear -------------------------------------------------

    /// <summary>The rules that use one of the names as target or fallback (a route or model being removed or renamed).</summary>
    public async Task<List<InUseItem>> UsingAsync(IReadOnlySet<string> names, CancellationToken ct) =>
        [.. (await ctx.Db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct)).Where(r => CatalogState.Uses(r, names)).Select(r => new InUseItem(r.Id, r.Name))];

    // ---- internals ---------------------------------------------------------------------------------------

    private async Task<RoutingRule> FindAsync(Guid id, CancellationToken ct) =>
        await ctx.Db.RoutingRules.Include(r => r.Targets).SingleOrDefaultAsync(r => r.Id == id, ct)
        ?? throw NotFound.Rule();

    /// <summary>Validates the request and writes it onto the rule.</summary>
    private async Task ApplyRequestAsync(RoutingRule rule, RoutingRuleRequest request, bool isNew, CancellationToken ct) =>
        (await validator.CheckedAsync(rule, request, isNew, ct)).WriteTo(rule, ctx.Db, ctx.Now);

    private async Task<RuleView> ViewAsync(RoutingRule rule, CancellationToken ct) => (await ViewsAsync([rule], ct))[0];

    private async Task<List<RuleView>> ViewsAsync(IReadOnlyCollection<RoutingRule> rules, CancellationToken ct)
    {
        var names = await owners.AllNamesAsync(rules.SelectMany(r => r.ScopeIds.Select(id => Owner.Of(r.Scope, id))).OfType<Owner>(), ct);
        var state = await CatalogState.LoadAsync(ctx.Db, ct);
        return [.. rules.Select(r => View(r, names, state))];
    }

    private static RuleView View(RoutingRule r, Dictionary<Owner, string> names, CatalogState state)
    {
        var ownerViews = r.ScopeIds
            .Select(id => new RuleOwnerView(id, Owner.Of(r.Scope, id) is { } owner && names.TryGetValue(owner, out var n) ? n : null))
            .OrderBy(o => o.Name is null).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var orphaned = r.Scope != RoutingScope.Global && !ownerViews.Any(o => o.Name is not null);
        var models = RuleInput.Of(r).Check(r.Id, state.Names.IsKnown);
        return new RuleView(
            r.Id, r.Name, r.Description, r.IsEnabled, r.IsTemplate, r.Priority, r.Scope.ToString(), [.. r.ScopeIds], ownerViews, orphaned, r.Condition, r.Chain,
            [.. r.Targets.OrderByDescending(t => t.Weight).ThenBy(t => t.Model, StringComparer.OrdinalIgnoreCase).Select(t => new RuleTargetView(t.Model, t.Weight))],
            r.Fallbacks,
            [.. models.UnknownTargets.Concat(models.UnknownFallbacks).Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. RoutingRuleSet.Check(r.ToDefinition()).Select(e => new RuleProblem(e.Message, e.Expression?.Position, e.Expression?.Length))],
            [.. r.Targets.Select(t => t.Model).Concat(r.Fallbacks).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(n => state.Problem(n) is { } problem ? new RuleModelProblem(n, problem) : null).OfType<RuleModelProblem>()],
            r.CreatedAt, r.UpdatedAt, r.Version);
    }
}

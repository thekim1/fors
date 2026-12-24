using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Routing;

namespace Fors.AdminApi.RoutingRules;

/// <summary>What stops a routing rule from being saved or turned on: the domain's own checks, its owners, its models and its name. Changes nothing.</summary>
public sealed class RoutingRuleValidator(AdminContext ctx, OwnerScopeResolver owners)
{
    /// <summary>The request as <paramref name="rule"/> would be saved with it; field errors are a validation fault. Changes nothing.</summary>
    internal async Task<RuleInput> CheckedAsync(RoutingRule rule, RoutingRuleRequest request, bool isNew, CancellationToken ct)
    {
        var input = RuleInput.From(request);
        // Owners the rule already had keep it valid while it is disabled, even if one of them is gone; new ones must exist.
        IReadOnlyCollection<Guid> unchanged = isNew || rule.Scope != input.Scope ? [] : rule.ScopeIds;
        var errors = await ProblemsAsync(rule.Id, input, unchanged, ct);
        if (errors.Count > 0)
        {
            throw ApiFaultException.Validation(errors);
        }

        await EnsureNameFreeAsync(input.Name, input.Scope, input.ScopeIds, rule.Id, ct);
        return input;
    }

    /// <summary>Everything that stops a rule from being saved, by field. Missing models only matter for an enabled rule.</summary>
    internal async Task<Dictionary<string, string[]>> ProblemsAsync(Guid id, RuleInput input, IReadOnlyCollection<Guid> unchanged, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        await CheckOwnersAsync(input.Scope, input.ScopeIds, input.IsEnabled ? [] : unchanged, requireOwner: input.IsEnabled, errors, ct);
        var problems = input.Check(id, (await ModelNames.LoadAsync(ctx.Db, ct)).IsKnown);
        foreach (var error in problems.Definition)
        {
            // Owner problems are reported by CheckOwnersAsync.
            if (error.AboutOwners)
            {
                continue;
            }

            var key = error.Expression is not null ? "condition" : "request";
            var text = error.Expression is { } e ? $"{e.Message} (character {e.Position + 1})" : error.Message;
            errors[key] = [.. errors.GetValueOrDefault(key, []), text];
        }

        AddModelProblems(problems, input.IsEnabled, errors);
        return errors;
    }

    internal static void AddModelProblems(RuleInput input, Guid id, Func<string, bool> known, Dictionary<string, string[]> errors) =>
        AddModelProblems(input.Check(id, known), input.IsEnabled, errors);

    /// <summary>
    /// A disabled rule may name models that do not exist yet (a template waiting for its route alias); enabling it is
    /// blocked until they do.
    /// </summary>
    private static void AddModelProblems(RuleProblems problems, bool enabled, Dictionary<string, string[]> errors)
    {
        if (!enabled)
        {
            return;
        }

        if (problems.UnknownTargets.Count > 0)
        {
            errors["targets"] = [$"Unknown model or alias: {string.Join(", ", problems.UnknownTargets)}. Create the alias or change the target before the rule is activated " +
                "(only chained rules may point to names that another rule handles)."];
        }

        if (problems.UnknownFallbacks.Count > 0)
        {
            errors["fallbacks"] = [$"Unknown fallback model or alias: {string.Join(", ", problems.UnknownFallbacks)}. Create the alias or change the fallback before the rule is activated."];
        }
    }

    /// <summary>
    /// Owners must be of the rule's kind and exist. <paramref name="unchanged"/> owners are not checked again (a disabled
    /// rule may keep an owner that has since been removed); an enabled rule needs at least one owner, all existing.
    /// </summary>
    internal async Task CheckOwnersAsync(RoutingScope scope, IReadOnlyList<Guid> scopeIds, IReadOnlyCollection<Guid> unchanged, bool requireOwner,
        Dictionary<string, string[]> errors, CancellationToken ct)
    {
        if (scope == RoutingScope.Global)
        {
            if (scopeIds.Count > 0)
            {
                errors["scopeIds"] = ["A global rule must not have owners."];
            }

            return;
        }

        if (scopeIds.Count == 0)
        {
            if (requireOwner)
            {
                errors["scopeIds"] = ["Choose at least one key, team or department the rule applies to."];
            }

            return;
        }

        if (scopeIds.Count > RoutingRuleSet.MaxOwners)
        {
            errors["scopeIds"] = [$"A rule can apply to at most {RoutingRuleSet.MaxOwners} owners."];
            return;
        }

        var check = scopeIds.Except(unchanged).Select(id => Owner.Of(scope, id)).OfType<Owner>().ToList();
        if (check.Count == 0)
        {
            return;
        }

        var found = await owners.AllNamesAsync(check, ct);
        var missing = check.Where(o => !found.ContainsKey(o)).Select(o => o.Id).ToList();
        if (missing.Count > 0)
        {
            var label = OwnerScopeResolver.Label(check[0].Kind);
            errors["scopeIds"] = [$"{label} does not exist: {string.Join(", ", missing)}. Link the rule to existing owners before it is activated."];
        }
    }

    /// <summary>A name is unique among global rules, and among the rules of a scope that share an owner.</summary>
    internal async Task EnsureNameFreeAsync(string name, RoutingScope scope, IReadOnlyList<Guid> scopeIds, Guid self, CancellationToken ct)
    {
        var lower = name.ToLowerInvariant();
#pragma warning disable CA1862, CA1304, CA1311 // the comparison must be translatable to SQL (lower() in the database)
        var sameName = await ctx.Db.RoutingRules.AsNoTracking()
            .Where(r => r.Id != self && r.Scope == scope && r.Name.ToLower() == lower).Select(r => r.ScopeIds).ToListAsync(ct);
#pragma warning restore CA1862, CA1304, CA1311
        if (scope == RoutingScope.Global ? sameName.Count > 0 : sameName.Any(other => other.Intersect(scopeIds).Any()))
        {
            throw new ApiFaultException(409, scope == RoutingScope.Global
                ? "There is already a global rule with the same name."
                : "There is already a rule with the same name for one of the rule's owners.");
        }
    }
}

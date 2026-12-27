using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Common;
using Fors.Domain.Entities;
using Fors.Domain.Keys;
using Fors.Domain.Routing;
using Fors.Domain.Routing.Expressions;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.RoutingRules;

/// <summary>Tries conditions and rules out without storing anything.</summary>
public sealed class RoutingRuleTester(AdminContext ctx, RoutingRuleValidator validator)
{
    private const string DryRunNote =
        "Only the usage values you supply (budgetUsed, tokensUsed, piiDetected, ...) are known to the rules; a condition that uses a value you left out does not match.";

    /// <summary>Live validation of a condition while it is being typed.</summary>
    public static ConditionCheckResult CheckCondition(string? condition)
    {
        var (expression, errors) = RoutingExpression.Compile(condition, RoutingSchema.Instance);
        return new ConditionCheckResult(
            errors.Count == 0,
            [.. errors.Select(ConditionError.Of)],
            expression?.Variables.Order(StringComparer.Ordinal).ToArray() ?? [],
            [.. RoutingSchema.Instance.Variables.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => new VariableView(v.Key, v.Value.ToString()))]);
    }

    /// <summary>Dry run: what would the stored, enabled rules, and the draft if there is one, do with this request, and why? Nothing is stored.</summary>
    public async Task<RuleTestResult> TestAsync(RoutingRuleTestRequest input, CancellationToken ct)
    {
        var stored = await ctx.Db.RoutingRules.AsNoTracking().Include(r => r.Targets).ToListAsync(ct);
        var definitions = stored.Select(r => r.ToDefinition()).ToList();
        if (input.Draft is { } draft)
        {
            var replaced = input.DraftId is { } id ? stored.SingleOrDefault(r => r.Id == id) ?? throw NotFound.Rule() : null;
            var rule = replaced ?? new RoutingRule { Name = draft.Name, CreatedAt = ctx.Now, UpdatedAt = ctx.Now };
            var checkedDraft = await validator.CheckedAsync(rule, draft, isNew: replaced is null, ct);
            definitions.RemoveAll(d => d.Id == rule.Id);
            definitions.Add((checkedDraft with { Condition = checkedDraft.Condition.Trim() }).Definition(rule.Id)); // as it would be stored
        }

        var (set, buildErrors) = RoutingRuleSet.Build(definitions);
        var context = await TestContextAsync(input, ct);

        var explain = new List<RuleEvaluation>();
        var random = input.Seed is { } seed ? new Random(seed) : Random.Shared;
        var decision = set.Evaluate(context, random, explain);

        var state = await CatalogState.LoadAsync(ctx.Db, ct);
        ModelInfoView ModelInfo(string name) =>
            state.Route(name) is { } route ? new ModelInfoView(name, true, "alias", route.Kind.ToString(), route.IsEnabled)
            : state.Names.Resolve(name) is { } model ? new ModelInfoView(name, true, "deployment", model.Kind.ToString(), model.IsEnabled)
            : new ModelInfoView(name, false, "unknown", null, false);

        return new RuleTestResult(
            decision.Matched, decision.PrimaryModel,
            [.. decision.Models.Select(ModelInfo)],
            [.. decision.Applied.Select(a => new AppliedRuleView(a.RuleId, a.Name, a.FromModel, a.ToModel))],
            decision.ChainLimitReached,
            [.. explain.Select(RuleEvaluationView.Of)],
            [.. buildErrors.Select(IgnoredRuleView.Of)],
            DryRunNote);
    }

    private async Task<RoutingContext> TestContextAsync(RoutingRuleTestRequest input, CancellationToken ct)
    {
        Guid? teamId = input.TeamId, departmentId = input.DepartmentId, keyId = input.KeyId;
        string? keyName = null, teamName = null, departmentName = null;
        IReadOnlySet<Guid>? lineage = null;

        if (keyId is { } kid)
        {
            var key = await ctx.Db.VirtualKeys.AsNoTracking().Include(k => k.Team!).ThenInclude(t => t.Department).SingleOrDefaultAsync(k => k.Id == kid, ct)
                ?? throw NotFound.Key();
            keyName = key.Name;
            teamId ??= key.TeamId;
            departmentId ??= teamId == key.TeamId ? key.Team?.DepartmentId : null; // another team than the key's has its own
            lineage = KeyRotation.Ancestors(kid, await ctx.Db.KeyRotationMapAsync(ct));
        }

        if (teamId is { } tid)
        {
            var team = await ctx.Db.Teams.AsNoTracking().Include(t => t.Department).SingleOrDefaultAsync(t => t.Id == tid, ct);
            teamName = team?.Name;
            departmentId ??= team?.DepartmentId;
        }

        if (departmentId is { } did)
        {
            departmentName = await ctx.Db.Departments.AsNoTracking().Where(d => d.Id == did).Select(d => d.Name).FirstOrDefaultAsync(ct);
        }

        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in input.Params ?? [])
        {
            parameters[name] = value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => value.GetDouble(),
                JsonValueKind.String => value.GetString(),
                _ => null,
            };
        }

        return new RoutingContext
        {
            Model = input.Model,
            Endpoint = input.Endpoint,
            Headers = input.Headers is null ? null : new Dictionary<string, string>(input.Headers, StringComparer.OrdinalIgnoreCase),
            Params = parameters,
            KeyId = keyId,
            KeyLineage = lineage,
            KeyName = keyName,
            TeamId = teamId,
            TeamName = teamName,
            DepartmentId = departmentId,
            DepartmentName = departmentName,
            BudgetUsed = input.BudgetUsed,
            TokensUsed = input.TokensUsed,
            PiiDetected = input.PiiDetected,
            PromptTokens = input.PromptTokens,
        };
    }
}

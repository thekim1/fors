using Fors.AdminApi.Operations;
using Fors.Domain.Entities;
using Fors.Domain.Routing;
using Fors.Infrastructure.Persistence;

namespace Fors.AdminApi.RoutingRules;

/// <summary>
/// A rule as written by the API or an import: names trimmed, empty and duplicate fallbacks and owners dropped. The
/// condition is checked as typed (error positions refer to the text the user sees) and stored trimmed.
/// </summary>
internal sealed record RuleInput(
    string Name, string? Description, bool IsEnabled, int Priority, RoutingScope Scope, IReadOnlyList<Guid> ScopeIds, string Condition, bool Chain,
    IReadOnlyList<RuleTarget> Targets, IReadOnlyList<string> Fallbacks)
{
    public static RuleInput From(RoutingRuleRequest r) =>
        Create(r.Name, r.Description, r.IsEnabled, r.Priority, r.Scope, r.ScopeIds, r.Condition, r.Chain, r.Targets, r.Fallbacks);

    /// <summary>Imported rules are always global: scoped rules' ids differ between environments.</summary>
    public static RuleInput From(ConfigRoutingRule r) =>
        Create(r.Name, r.Description, r.IsEnabled, r.Priority, RoutingScope.Global, null, r.Condition, r.Chain, r.Targets, r.Fallbacks);

    /// <summary>A stored rule, for checks that do not come with a request (the on/off switch, reassigning).</summary>
    public static RuleInput Of(RoutingRule r) => new(
        r.Name, r.Description, r.IsEnabled, r.Priority, r.Scope, [.. r.ScopeIds], r.Condition, r.Chain,
        [.. r.Targets.Select(t => new RuleTarget(t.Model, t.Weight))], [.. r.Fallbacks]);

    /// <summary>The owners as stored: distinct, without empty ids (a global rule sent with owners is rejected by <see cref="RoutingRuleValidator.CheckOwnersAsync"/>).</summary>
    public static IReadOnlyList<Guid> Owners(IEnumerable<Guid>? ids) => [.. (ids ?? []).Where(id => id != Guid.Empty).Distinct()];

    private static RuleInput Create(string name, string? description, bool isEnabled, int priority, RoutingScope scope, IEnumerable<Guid>? scopeIds,
        string? condition, bool chain, IEnumerable<RuleTargetRequest> targets, IEnumerable<string>? fallbacks) => new(
        name.Trim(), description, isEnabled, priority, scope, Owners(scopeIds), condition ?? "", chain,
        [.. targets.Select(t => new RuleTarget(t.Model.Trim(), t.Weight))],
        [.. (fallbacks ?? []).Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]);

    public RoutingRuleDefinition Definition(Guid id) => new(id, Name, IsEnabled, Priority, Scope, ScopeIds, Condition, Chain, Targets, Fallbacks);

    /// <summary>Only chained rules may target names that another rule handles; fallbacks must always exist.</summary>
    public RuleProblems Check(Guid id, Func<string, bool> known) => new(
        RoutingRuleSet.Check(Definition(id)),
        Chain ? [] : [.. Targets.Where(t => !known(t.Model)).Select(t => t.Model)],
        [.. Fallbacks.Where(f => !known(f))]);

    /// <summary>Writes the checked input onto a rule, replacing its targets.</summary>
    public void WriteTo(RoutingRule rule, GatewayDbContext db, DateTimeOffset now)
    {
        rule.Name = Name;
        rule.Description = Description;
        rule.IsEnabled = IsEnabled;
        rule.Priority = Priority;
        rule.Scope = Scope;
        rule.ScopeIds = [.. ScopeIds];
        rule.IsTemplate = false;
        rule.Condition = Condition.Trim();
        rule.Chain = Chain;
        rule.Fallbacks = [.. Fallbacks];
        rule.UpdatedAt = now;
        db.RoutingRuleTargets.RemoveRange(rule.Targets);
        rule.Targets = [.. Targets.Select(t => new RoutingRuleTarget { RoutingRuleId = rule.Id, Model = t.Model, Weight = t.Weight })];
        db.RoutingRuleTargets.AddRange(rule.Targets);
    }
}

/// <summary>Why a rule cannot be saved: the domain's own checks, and names that are neither a route alias nor a model.</summary>
internal sealed record RuleProblems(IReadOnlyList<RuleBuildError> Definition, IReadOnlyList<string> UnknownTargets, IReadOnlyList<string> UnknownFallbacks);

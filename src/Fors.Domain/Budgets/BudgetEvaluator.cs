using Fors.Domain.Entities;

namespace Fors.Domain.Budgets;

/// <summary>A budget together with how much has been spent (and reserved) in its current period.</summary>
public sealed record BudgetState(Budget Budget, PeriodWindow Window, decimal SpentUsd);

public sealed record BudgetDecision(bool Allowed, BudgetState? ExceededBudget)
{
    public static readonly BudgetDecision Allow = new(true, null);
}

public static class BudgetEvaluator
{
    /// <summary>
    /// Hard limit: a request is rejected if ANY budget up the hierarchy (key → team → förvaltning)
    /// has reached 100 % of its limit.
    /// </summary>
    public static BudgetDecision Evaluate(IEnumerable<BudgetState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var exceeded = states
            .Where(s => s.Budget.IsActive && s.SpentUsd >= s.Budget.Limit)
            .OrderBy(s => s.Budget.Scope == BudgetScope.VirtualKey ? 0 : s.Budget.Scope == BudgetScope.Team ? 1 : 2)
            .FirstOrDefault();
        return exceeded is null ? BudgetDecision.Allow : new BudgetDecision(false, exceeded);
    }

    /// <summary>Whether use of <paramref name="used"/>, in the budget's unit (USD or tokens), is at or above <paramref name="threshold"/> % of its limit.</summary>
    public static bool HasReached(Budget budget, int threshold, decimal used)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return budget.Limit > 0 && threshold is > 0 and <= 1000 && used * 100 >= budget.Limit * threshold;
    }

    public static decimal PercentUsed(decimal spent, decimal limit) =>
        limit <= 0 ? 0 : Math.Round(spent / limit * 100m, 1, MidpointRounding.AwayFromZero);

    /// <summary>
    /// How full a counter is, as a percentage clamped to 0-100 (not rounded). A limit of zero or less is always
    /// full, matching enforcement, which rejects when spend has reached the limit.
    /// </summary>
    public static double UtilisationPercent(decimal spent, decimal limit) =>
        limit <= 0 ? 100 : (double)Math.Clamp(spent / limit * 100m, 0m, 100m);
}

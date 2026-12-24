using Microsoft.EntityFrameworkCore;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Common;
using Fors.AdminApi.Operations;
using Fors.Domain.Entities;
using Fors.Domain.Routing;

namespace Fors.AdminApi.RoutingRules;

/// <summary>Takes global routing rules from an imported configuration document (<see cref="ConfigTransferService"/>).</summary>
public sealed class RoutingRuleImporter(AdminContext ctx)
{
    /// <summary>
    /// Imports global rules by name (create or update; rules not in the document are left alone, as with routes).
    /// Every rule is validated like one saved through the API; an invalid rule fails the whole import.
    /// <paramref name="importedNames"/> are routes created by the same import, not saved yet.
    /// </summary>
    public async Task<(int Created, int Updated)> ImportGlobalAsync(IReadOnlyCollection<ConfigRoutingRule> items, IReadOnlyCollection<string> importedNames, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return (0, 0);
        }

        var saved = await ModelNames.LoadAsync(ctx.Db, ct);
        var imported = new HashSet<string>(importedNames, StringComparer.OrdinalIgnoreCase);
        bool Known(string name) => saved.IsKnown(name) || imported.Contains(name);
        var existing = await ctx.Db.RoutingRules.Include(r => r.Targets).Where(r => r.Scope == RoutingScope.Global).ToListAsync(ct);
        int created = 0, updated = 0;
        foreach (var item in items)
        {
            var input = RuleInput.From(item);
            var rule = existing.FirstOrDefault(r => string.Equals(r.Name, input.Name, StringComparison.OrdinalIgnoreCase));
            var problems = input.Check(rule?.Id ?? Guid.Empty, Known);
            var problem = problems.Definition.Select(e => e.Message).FirstOrDefault()
                ?? (input.IsEnabled ? problems.UnknownTargets.Select(t => $"unknown model or alias '{t}'").FirstOrDefault() : null)
                ?? (input.IsEnabled ? problems.UnknownFallbacks.Select(f => $"unknown fallback model or alias '{f}'").FirstOrDefault() : null);
            if (problem is not null)
            {
                throw new ApiFaultException(400, $"The routing rule '{input.Name}' is invalid: {problem.TrimEnd('.')}.");
            }

            if (rule is null)
            {
                rule = new RoutingRule { Name = input.Name, CreatedAt = ctx.Now };
                ctx.Db.RoutingRules.Add(rule);
                created++;
            }
            else
            {
                updated++;
            }

            input.WriteTo(rule, ctx.Db, ctx.Now);
        }

        return (created, updated);
    }
}

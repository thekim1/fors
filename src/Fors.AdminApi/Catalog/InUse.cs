namespace Fors.AdminApi.Catalog;

/// <summary>A route or routing rule that stands in the way of a change.</summary>
public sealed record InUseItem(Guid Id, string Name);

/// <summary>The 409 for something routes or routing rules still use: it names all of them, also as data, so a client can link to each.</summary>
internal static class InUse
{
    public const string Code = "in_use";

    /// <summary>Throws when there is anything in the way. <paramref name="what"/> e.g. "The model", <paramref name="action"/> e.g. "deleted".</summary>
    public static void ThrowIfAny(string what, string action, IReadOnlyCollection<InUseItem> routes, IReadOnlyCollection<InUseItem> rules)
    {
        if (routes.Count + rules.Count == 0)
        {
            return;
        }

        var used = string.Join(" and ", new[] { Named("the route", routes), Named("the routing rule", rules) }.OfType<string>());
        throw new ApiFaultException(409, $"{what} cannot be {action}: it is used by {used}. Change {(routes.Count + rules.Count == 1 ? "it" : "them")} first.",
            new Dictionary<string, object?> { ["code"] = Code, ["routes"] = Sorted(routes), ["routingRules"] = Sorted(rules) });
    }

    private static InUseItem[] Sorted(IEnumerable<InUseItem> items) => [.. items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];

    private static string? Named(string kind, IReadOnlyCollection<InUseItem> items) =>
        items.Count == 0 ? null : $"{kind}{(items.Count == 1 ? "" : "s")} {string.Join(", ", Sorted(items).Select(i => i.Name))}";
}

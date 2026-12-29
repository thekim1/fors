using System.Globalization;
using System.Text;
using Fors.AdminApi.Attention;
using Fors.AdminApi.Budgets;
using Fors.Domain;
using Fors.Domain.Budgets;

namespace Fors.AdminApi.Notifications;

/// <summary>
/// The emails' text, in the words of the Overview's <i>Needs attention</i> (<c>src/admin-ui/src/utils/attention.ts</c>). Names and amounts
/// only: never prompts, answers, credentials or a provider's error text.
/// </summary>
public static class EmailText
{
    /// <summary>The rest is on the Overview; the first email to a list can be about everything there is.</summary>
    public const int MaxItems = 50;

    private const int MaxNames = 10;

    /// <summary>What an item belongs to; null for one that is not sent by email.</summary>
    public static NotificationTopic? TopicOf(AttentionKind kind) => kind switch
    {
        AttentionKind.CredentialRejected or AttentionKind.OutOfCredit or AttentionKind.CircuitOpen => NotificationTopic.Providers,
        AttentionKind.BudgetAlert => NotificationTopic.Budgets,
        AttentionKind.RouteFails or AttentionKind.RuleFails or AttentionKind.RuleIgnored or AttentionKind.RuleMissesModel or AttentionKind.RuleNeedsOwner => NotificationTopic.Routing,
        AttentionKind.ModelsUnlisted or AttentionKind.ModelRetiring => NotificationTopic.Models,
        AttentionKind.KeyExpiring => NotificationTopic.Keys,
        AttentionKind.ModelsUnpriced => NotificationTopic.Prices,
        _ => null, // that emails fail cannot be told by email
    };

    public static EmailMessage Test(string to, string? consoleUrl) => new([to], "Fors: test email",
        "This is a test from Fors. Email notifications can reach this address.\n" + Link(consoleUrl));

    /// <param name="items">Most severe first, at least one.</param>
    public static EmailMessage Notification(IReadOnlyList<string> to, string listName, IReadOnlyList<AttentionItem> items, string? consoleUrl) =>
        Compose(to, items, consoleUrl,
            $"Sent to the list \"{Clean(listName)}\". You are told once about each thing. A gateway admin changes this in Fors under Settings > Email notifications.");

    /// <summary>As <see cref="Notification"/>, about one department's own keys and budgets.</summary>
    public static EmailMessage ForDepartment(IReadOnlyList<string> to, string department, IReadOnlyList<AttentionItem> items, string? consoleUrl) =>
        Compose(to, items, consoleUrl,
            $"Sent for the department \"{Clean(department)}\". You are told once about each thing. A department admin changes this in Fors under Organisation.");

    private static EmailMessage Compose(IReadOnlyList<string> to, IReadOnlyList<AttentionItem> items, string? consoleUrl, string why)
    {
        ArgumentNullException.ThrowIfNull(items);
        var subject = items.Count == 1
            ? $"Fors: {Label(items[0].Kind)}: {Clean(items[0].Name)}"
            : $"Fors: {items.Count} things need attention";
        var body = new StringBuilder();
        foreach (var group in items.Take(MaxItems).GroupBy(i => i.Severity))
        {
            body.Append(group.Key switch
            {
                AttentionSeverity.Critical => "FAILS NOW",
                AttentionSeverity.Warning => "NEEDS A DECISION",
                _ => "WORTH A LOOK",
            }).Append("\n\n");
            foreach (var item in group)
            {
                body.Append("* ").Append(Label(item.Kind)).Append(": ").Append(Clean(item.Name)).Append('\n')
                    .Append("  ").Append(Clean(Describe(item))).Append("\n\n");
            }
        }

        if (items.Count > MaxItems)
        {
            body.Append(CultureInfo.InvariantCulture, $"And {items.Count - MaxItems} more, on the Overview.\n\n");
        }

        body.Append(Link(consoleUrl));
        body.Append("\n-- \n").Append(why).Append('\n');
        return new EmailMessage(to, subject, body.ToString());
    }

    private static string Link(string? consoleUrl) => consoleUrl is null ? "" : $"Open Fors: {consoleUrl}/\n";

    private static string Label(AttentionKind kind) => kind switch
    {
        AttentionKind.CredentialRejected => "Credential rejected",
        AttentionKind.OutOfCredit => "Out of credit",
        AttentionKind.CircuitOpen => "Circuit open",
        AttentionKind.ModelsUnlisted => "Model no longer offered",
        AttentionKind.RouteFails => "Route fails",
        AttentionKind.RuleFails => "Routing rule fails",
        AttentionKind.BudgetAlert => "Budget alert",
        AttentionKind.KeyExpiring => "Key expires soon",
        AttentionKind.ModelRetiring => "Model retires",
        AttentionKind.RuleIgnored => "Routing rule ignored",
        AttentionKind.RuleMissesModel => "Routing rule names a missing model",
        AttentionKind.RuleNeedsOwner => "Routing rule needs an owner",
        AttentionKind.ModelsUnpriced => "No price",
        _ => "Needs attention",
    };

    private static string Describe(AttentionItem item) => item.Kind switch
    {
        AttentionKind.CredentialRejected =>
            "The provider does not accept the stored credential. Requests use other providers where a route has one, and fail otherwise. Save a new credential.",
        AttentionKind.OutOfCredit =>
            "The account has no credit left or has reached its spending limit. Requests use other providers where a route has one, and fail otherwise. Add credit, then close the circuit.",
        AttentionKind.CircuitOpen => "Requests try this provider only after all others, until the circuit closes.",
        AttentionKind.ModelsUnlisted => $"The provider no longer offers {Names(item.Models)}." +
            (item.Failing is { Count: > 0 } failing ? $" No working target left: {Names(failing)}." : " Routes use their other targets."),
        AttentionKind.RouteFails => "None of its targets works, so every request to the route fails.",
        AttentionKind.RuleFails => "None of its targets and fallbacks works, so every request the rule matches fails.",
        AttentionKind.BudgetAlert when item.Alert is { } alert => Budget(alert) +
            (item.Severity == AttentionSeverity.Critical ? " Requests are refused until the period ends or the limit is raised." : ""),
        AttentionKind.KeyExpiring => $"The key of {item.Context} stops working {Local(item.ExpiresAt)}. " +
            (item.CredentialKey ? "It is an integration's credential key: ask a gateway admin to rotate it or change its date." : "Rotate it or change its date."),
        AttentionKind.ModelRetiring => $"{item.Context} retires the model on {item.RetiresOn:yyyy-MM-dd}. Replace it with another one.",
        AttentionKind.RuleIgnored => $"The gateway does not use this rule. {item.Message}",
        AttentionKind.RuleMissesModel => $"The rule uses models that do not exist: {Names(item.Models)}.",
        AttentionKind.RuleNeedsOwner => "The key, team or department it was for no longer exists, so it never applies.",
        AttentionKind.ModelsUnpriced => $"The cost of {Names(item.Models)} is not counted in usage and budgets. Set a price, 0 for a free model.",
        _ => "",
    };

    private static string Budget(AlertDto alert)
    {
        var scope = alert.Scope switch { BudgetScope.Department => "The department's", BudgetScope.Team => "The team's", _ => "The key's" };
        return alert.SpentTokens is { } tokens
            ? string.Create(CultureInfo.InvariantCulture, $"{scope} token quota passed {alert.ThresholdPercent}%: {tokens:N0} of {alert.LimitTokens:N0} tokens.")
            : string.Create(CultureInfo.InvariantCulture, $"{scope} budget passed {alert.ThresholdPercent}%: {alert.SpentUsd:N2} of {alert.LimitUsd:N2} USD.");
    }

    private static string Local(DateTimeOffset? at) =>
        at is { } time ? TimeZoneInfo.ConvertTime(time, BudgetPeriods.Stockholm).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "soon";

    private static string Names(IReadOnlyList<string>? names) => names is null ? ""
        : string.Join(", ", names.Take(MaxNames)) + (names.Count > MaxNames ? $" and {names.Count - MaxNames} more" : "");

    /// <summary>On one line: a name must not be able to look like another part of the message.</summary>
    private static string Clean(string text) =>
        string.Join(' ', new string([.. text.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

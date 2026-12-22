using System.Globalization;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Budgets;

/// <summary>What the receiver of <c>Gateway:AlertWebhookUrl</c> understands.</summary>
public enum AlertWebhookFormat
{
    /// <summary>The alert's own fields (docs/admin-api.md), for an automation flow or a service of your own.</summary>
    Json = 0,

    /// <summary>A message for an incoming webhook of the Teams Workflows app.</summary>
    Teams = 1,

    /// <summary>A message for a Slack incoming webhook.</summary>
    Slack = 2,
}

/// <summary>An alert as people read it in a chat. <c>Page</c>: where in the admin console to do something about it.</summary>
internal sealed record AlertMessage(string Title, string Text, string Page)
{
    public static AlertMessage Test { get; } = new("Test alert from Fors", "Alerts about budgets and provider accounts will arrive here.", "settings/alerts");

    public static AlertMessage Budget(AlertEvent alert, string? name)
    {
        var scope = alert.Scope switch
        {
            BudgetScope.Department => "Department",
            BudgetScope.Team => "Team",
            _ => "Key",
        };
        var used = alert is { SpentTokens: { } spent, LimitTokens: { } limit }
            ? string.Create(CultureInfo.InvariantCulture, $"{spent:#,0} of {limit:#,0} tokens")
            : string.Create(CultureInfo.InvariantCulture, $"${alert.SpentUsd:#,0.00##} of ${alert.LimitUsd:#,0.00##}");
        return new($"{scope} {name ?? alert.ScopeId.ToString()} has reached {alert.ThresholdPercent.ToString(CultureInfo.InvariantCulture)} % of its budget",
            $"Used {used} in the current period.", "budgets");
    }

    public static AlertMessage Account(string provider, CircuitReason reason)
    {
        const string Effect = "Requests to it fail or are answered by another provider.";
        return reason == CircuitReason.OutOfCredit
            ? new($"Provider {provider} is out of credit", $"{Effect} Add credit to the account at the provider.", "providers")
            : new($"Provider {provider} rejects its credential", $"{Effect} Save a new credential for it in Fors.", "providers");
    }

    /// <summary>
    /// The message in a chat service's own format. Names are chosen by the people who administer teams and keys, so they are never read
    /// as formatting, links or mentions.
    /// </summary>
    public JsonNode ToChat(AlertWebhookFormat format, string? adminUrl)
    {
        var link = string.IsNullOrEmpty(adminUrl) ? null : $"{adminUrl.TrimEnd('/')}/{Page}";
        return format == AlertWebhookFormat.Slack ? Slack(link) : Teams(link);
    }

    private JsonObject Slack(string? link) => new()
    {
        ["text"] = $"*{Escape(Title)}*\n{Escape(Text)}{(link is null ? "" : $"\n<{Escape(link)}|Open Fors>")}",
        ["unfurl_links"] = false,
    };

    /// <summary>The three characters Slack gives a meaning: without them a text holds no link and no mention.</summary>
    private static string Escape(string text) => text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private JsonObject Teams(string? link)
    {
        var card = new JsonObject
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.2",
            ["body"] = new JsonArray(Paragraph(Title, title: true), Paragraph(Text, title: false)),
        };
        if (link is not null)
        {
            card["actions"] = new JsonArray(new JsonObject { ["type"] = "Action.OpenUrl", ["title"] = "Open Fors", ["url"] = link });
        }

        return new JsonObject
        {
            ["type"] = "message",
            ["attachments"] = new JsonArray(new JsonObject { ["contentType"] = "application/vnd.microsoft.card.adaptive", ["content"] = card }),
        };
    }

    /// <summary>A <c>RichTextBlock</c>, since a <c>TextBlock</c> reads Markdown.</summary>
    private static JsonObject Paragraph(string text, bool title)
    {
        var run = new JsonObject { ["type"] = "TextRun", ["text"] = text };
        if (title)
        {
            run["weight"] = "Bolder";
            run["size"] = "Medium";
        }

        return new JsonObject { ["type"] = "RichTextBlock", ["inlines"] = new JsonArray(run) };
    }
}

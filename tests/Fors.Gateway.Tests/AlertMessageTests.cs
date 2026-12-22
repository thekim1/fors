using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Tests;

/// <summary>Alerts as Teams and Slack get them.</summary>
public sealed class AlertMessageTests
{
    private static readonly AlertEvent Budget = new() { Scope = BudgetScope.Team, ScopeId = Guid.NewGuid(), ThresholdPercent = 80, SpentUsd = 1234.5m, LimitUsd = 1500 };

    [Fact]
    public void Slack_gets_a_text_with_a_link_to_the_console()
    {
        var message = AlertMessage.Budget(Budget, "Dev").ToChat(AlertWebhookFormat.Slack, "https://admin.example.se/");
        message["text"]!.GetValue<string>().ShouldBe(
            "*Team Dev has reached 80 % of its budget*\nUsed $1,234.50 of $1,500.00 in the current period.\n<https://admin.example.se/budgets|Open Fors>");
    }

    [Fact]
    public void Teams_gets_an_adaptive_card()
    {
        var message = AlertMessage.Account("openai", CircuitReason.CredentialRejected).ToChat(AlertWebhookFormat.Teams, "https://admin.example.se");
        message["type"]!.GetValue<string>().ShouldBe("message");
        var attachment = message["attachments"]!.AsArray().ShouldHaveSingleItem()!;
        attachment["contentType"]!.GetValue<string>().ShouldBe("application/vnd.microsoft.card.adaptive");
        var card = attachment["content"]!;
        (card["type"]!.GetValue<string>(), card["version"]!.GetValue<string>()).ShouldBe(("AdaptiveCard", "1.2"));
        Texts(card).ShouldBe(["Provider openai rejects its credential", "Requests to it fail or are answered by another provider. Save a new credential for it in Fors."]);
        var action = card["actions"]!.AsArray().ShouldHaveSingleItem()!;
        (action["type"]!.GetValue<string>(), action["url"]!.GetValue<string>()).ShouldBe(("Action.OpenUrl", "https://admin.example.se/providers"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")] // the compose files pass an unset FORS_ADMIN_PUBLIC_URL as ""
    public void Without_the_consoles_address_there_is_no_link(string? adminUrl)
    {
        AlertMessage.Test.ToChat(AlertWebhookFormat.Slack, adminUrl)["text"]!.GetValue<string>().ShouldNotContain("Open Fors");
        AlertMessage.Test.ToChat(AlertWebhookFormat.Teams, adminUrl)["attachments"]![0]!["content"]!["actions"].ShouldBeNull();
    }

    [Fact]
    public void A_name_is_neither_a_mention_nor_a_link()
    {
        const string name = "<!channel> <https://evil.test|R&D> [click](https://evil.test)";
        var message = AlertMessage.Budget(Budget, name);
        var slack = message.ToChat(AlertWebhookFormat.Slack, null)["text"]!.GetValue<string>();
        slack.ShouldContain("&lt;!channel&gt; &lt;https://evil.test|R&amp;D&gt;");
        slack.ShouldNotContain("<");

        // A TextRun is plain text; a TextBlock would read the Markdown.
        var card = message.ToChat(AlertWebhookFormat.Teams, null)["attachments"]![0]!["content"]!;
        Texts(card)[0].ShouldContain(name);
        card["body"]!.AsArray().ShouldAllBe(b => b!["type"]!.GetValue<string>() == "RichTextBlock");
    }

    [Fact]
    public void A_token_budget_is_told_in_tokens_and_an_unknown_name_by_its_id()
    {
        var alert = new AlertEvent { Scope = BudgetScope.VirtualKey, ScopeId = Guid.NewGuid(), ThresholdPercent = 100, SpentTokens = 1_000_400, LimitTokens = 1_000_000 };
        var message = AlertMessage.Budget(alert, null);
        message.Title.ShouldBe($"Key {alert.ScopeId} has reached 100 % of its budget");
        message.Text.ShouldBe("Used 1,000,400 of 1,000,000 tokens in the current period.");
    }

    private static List<string> Texts(JsonNode card) => [.. card["body"]!.AsArray().Select(b => b!["inlines"]![0]!["text"]!.GetValue<string>())];
}

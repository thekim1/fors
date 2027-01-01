using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

public sealed class AnthropicBetasTests
{
    private static (string? Selected, string LeftOut) Select(string header, bool tools = false, bool storage = false)
    {
        var leftOut = new List<string>();
        return (AnthropicBetas.Select([header], tools, storage, leftOut), string.Join(' ', leftOut));
    }

    [Fact]
    public void What_claude_code_sends_is_passed_on_unchanged()
    {
        // claude 2.1.358 with an ANTHROPIC_BASE_URL, in auto mode
        const string sent = "claude-code-20250219,interleaved-thinking-2025-05-14,context-management-2025-06-27,per-turn-control-2026-07-01,"
            + "mid-conversation-tool-changes-2026-07-01,thinking-token-count-2026-05-13,advanced-tool-use-2025-11-20,effort-2025-11-24,"
            + "dangerous-tool-use-2026-09-03,afk-mode-2026-01-31";

        Select(sent).ShouldBe((sent, ""));
    }

    [Theory]
    [InlineData("server-side-fallback-2026-07-01")] // another model than the key may use
    [InlineData("advisor-tool-2026-03-01")]
    [InlineData("fast-mode-2026-02-01")] // another price
    [InlineData("compact-2026-09-04")] // tokens outside the usage
    [InlineData("user-profiles-2026-08-18")]
    [InlineData("oauth-2025-04-20")]
    [InlineData("some-future-feature-2027-03-01")]
    public void Betas_that_reach_past_the_key_or_are_unknown_are_left_out_whatever_the_key_allows(string beta) =>
        Select(beta, tools: true, storage: true).ShouldBe((null, beta));

    [Theory]
    [InlineData("inline-tools-2026-09-15", true)]
    [InlineData("mcp-client-2026-11-21", true)]
    [InlineData("code-execution-2025-05-22", true)]
    [InlineData("files-api-2025-04-14", false)]
    [InlineData("message-threads-2026-08-12", false)]
    public void Provider_tools_and_storage_take_the_keys_permission(string beta, bool tool)
    {
        Select(beta, tools: !tool, storage: tool).ShouldBe((null, beta));
        Select(beta, tools: tool, storage: !tool).ShouldBe((beta, ""));
    }

    [Theory]
    [InlineData("effort")]
    [InlineData("-2025-11-24")]
    [InlineData("2025-11-24")]
    [InlineData("effort-2025-11-2x")]
    [InlineData("effort-2025-11-24-extra")]
    [InlineData("EFFORT-2025-11-24")]
    [InlineData("effort-2025-11-24\r\nx-api-key: other")]
    [InlineData("effort-２０２５-11-24")]
    public void Only_a_known_name_with_a_date_passes(string beta) => Select(beta).Selected.ShouldBeNull();

    [Fact]
    public void Repeated_headers_become_one_value_without_repeats()
    {
        var leftOut = new List<string>();

        AnthropicBetas.Select([" effort-2025-11-24 ,, context-1m-2025-08-07", null, "effort-2025-11-24,nope-2026-01-01"], false, false, leftOut)
            .ShouldBe("effort-2025-11-24,context-1m-2025-08-07");

        leftOut.ShouldBe(["nope-2026-01-01"]);
    }

    [Fact]
    public void The_number_of_betas_is_bounded()
    {
        var many = string.Join(',', Enumerable.Range(1000, 500).Select(year => $"effort-{year}-01-01"));

        Select(many).Selected!.Split(',').Length.ShouldBe(50);
    }
}

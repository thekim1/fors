using Fors.Domain.Providers;

namespace Fors.Domain.Tests;

public sealed class ClaudeModelTests
{
    /// <summary>Every way in which Anthropic and the clouds write a model's name: the version has to be read right, and a date is not one.</summary>
    [Theory]
    [InlineData("claude-opus-5-6", 5, 6)]
    [InlineData("claude-opus-5", 5, 0)]
    [InlineData("claude-opus-4-20250514", 4, 0)]
    [InlineData("claude-haiku-4-5-20251001", 4, 5)]
    [InlineData("claude-3-7-sonnet-20250219", 3, 7)]
    [InlineData("claude-3-opus-20240229", 3, 0)]
    [InlineData("claude-2.1", 2, 1)]
    [InlineData("Claude-Opus-4.6", 4, 6)]
    [InlineData("claude-opus-5-5-fast", 5, 5)]
    [InlineData("eu.anthropic.claude-sonnet-4-5-20250929-v1:0", 4, 5)]
    [InlineData("global.anthropic.claude-opus-4-6-v1", 4, 6)]
    [InlineData("arn:aws:bedrock:eu-north-1:123456789012:inference-profile/eu.anthropic.claude-sonnet-4-6", 4, 6)]
    [InlineData("claude-opus-4-5@20251101", 4, 5)]
    [InlineData("claude-sonnet-4@20250514", 4, 0)]
    [InlineData("anthropic/claude-sonnet-5-5", 5, 5)]
    public void Reads_the_version(string name, int major, int minor)
    {
        var model = ClaudeModel.Of(name);
        model.IsClaude.ShouldBeTrue();
        model.IsUpTo(major, minor).ShouldBeTrue();
        model.IsUpTo(major, minor - 1).ShouldBeFalse();
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("claude-mythos-preview")]
    [InlineData("our-claude")]
    public void Without_a_version_it_counts_as_the_newest(string name)
    {
        var model = ClaudeModel.Of(name);
        (model.IsClaude, model.IsUpTo(99, 99)).ShouldBe((true, false));
        (model.TakesSampling, model.CanBeForcedToUseTools, model.CanStopThinking, model.Effort("max")).ShouldBe((false, false, false, "max"));
    }

    [Theory]
    [InlineData("gpt-6")]
    [InlineData("our-deployment")]
    [InlineData("")]
    public void Another_name_says_nothing_so_everything_is_sent(string name)
    {
        var model = ClaudeModel.Of(name);
        (model.IsClaude, model.IsUpTo(99, 99)).ShouldBe((false, false));
        (model.TakesSampling, model.CanBeForcedToUseTools, model.CanStopThinking, model.Effort("xhigh")).ShouldBe((true, true, true, "xhigh"));
        default(ClaudeModel).ShouldBe(model);
    }

    /// <summary>What Anthropic answers with a 400, model by model (its migration guides, December 2026).</summary>
    [Theory]
    [InlineData("claude-3-haiku-20240307", true, true, true)]
    [InlineData("claude-haiku-4-5", true, true, true)]
    [InlineData("claude-sonnet-4-6", true, true, true)]
    [InlineData("claude-opus-4-7", false, true, true)]
    [InlineData("claude-opus-4-8", false, true, true)]
    [InlineData("claude-opus-5", false, true, true)]
    [InlineData("claude-sonnet-5", false, true, true)]
    [InlineData("claude-fable-5", false, true, false)]
    [InlineData("claude-mythos-5", false, true, false)]
    [InlineData("claude-haiku-5-5", false, true, true)]
    [InlineData("claude-opus-5-5", false, false, false)]
    [InlineData("claude-sonnet-5-5", false, false, false)]
    [InlineData("claude-fable-5-1", false, false, false)]
    [InlineData("claude-fable-5-2", false, false, false)]
    [InlineData("claude-mythos-5-2", false, false, false)]
    [InlineData("claude-opus-5-6", false, false, false)]
    [InlineData("claude-sonnet-5-6", false, false, false)]
    public void Newer_models_take_less(string name, bool sampling, bool forcedTools, bool noThinking)
    {
        var model = ClaudeModel.Of(name);
        (model.TakesSampling, model.CanBeForcedToUseTools, model.CanStopThinking).ShouldBe((sampling, forcedTools, noThinking));
    }

    /// <summary>What a client that sets no limit gets has to be allowed by the model, and leave room for its thinking.</summary>
    [Theory]
    [InlineData("claude-opus-5-6", 16_000)]
    [InlineData("claude-opus-4-1-20250805", 16_000)] // 32,000 at most
    [InlineData("claude-3-7-sonnet-20250219", 16_000)]
    [InlineData("claude-3-5-haiku-20241022", 4_096)] // 8,192 at most
    [InlineData("claude-3-haiku-20240307", 4_096)] // the most it can
    [InlineData("our-deployment", 4_096)]
    public void Without_a_limit_of_the_clients_there_is_one_the_model_allows(string name, int expected) => ClaudeModel.Of(name).DefaultMaxTokens.ShouldBe(expected);

    [Theory]
    [InlineData("claude-opus-5-6", "low medium high xhigh max")]
    [InlineData("claude-haiku-5-5", "low medium high xhigh max")]
    [InlineData("claude-opus-4-7", "low medium high xhigh max")]
    [InlineData("claude-opus-4-6", "low medium high high max")]
    [InlineData("claude-sonnet-4-6", "low medium high high max")]
    [InlineData("claude-opus-4-5", "low medium high high high")]
    public void Effort_is_the_closest_one_the_model_has(string name, string expected)
    {
        var model = ClaudeModel.Of(name);
        string.Join(' ', new[] { "low", "medium", "high", "xhigh", "max" }.Select(model.Effort)).ShouldBe(expected);
        (model.Effort("none"), model.Effort("minimal")).ShouldBe(("low", "low"));
    }

    [Theory]
    [InlineData("claude-sonnet-4-5")]
    [InlineData("claude-haiku-4-5")]
    [InlineData("claude-opus-4-1")]
    [InlineData("claude-3-7-sonnet-20250219")]
    public void Older_models_have_no_effort(string name) => ClaudeModel.Of(name).Effort("high").ShouldBeNull();
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Fors.Domain.Providers;

/// <summary>
/// What a Claude model can be asked for, read from its name. Anthropic takes fewer settings with each generation and answers the others with a
/// 400, so what is right for one model stops the next. Anthropic lists it per model in the migration guides:
/// https://platform.claude.com/docs/en/models/overview.
/// <para>
/// A Claude name without a version (<c>claude-mythos-preview</c>, or <c>claude</c> typed as the base model) counts as the newest. A name that is
/// not Claude's says nothing (another model behind Anthropic's API, a deployment with a name of its own): that model is asked for anything.
/// </para>
/// </summary>
public readonly partial record struct ClaudeModel
{
    private const int Newest = int.MaxValue;

    /// <summary>Null when the name is not Claude's; empty when it does not say.</summary>
    private readonly string? _family;

    /// <summary>The version as a number to compare: 406 for 4.6.</summary>
    private readonly int _version;

    private ClaudeModel(string family, int version)
    {
        _family = family;
        _version = version;
    }

    /// <summary>The model with this name, in any of the clouds' ways of writing it.</summary>
    public static ClaudeModel Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Named().Match(name) is not { Success: true } match)
        {
            return name.Contains("claude", StringComparison.OrdinalIgnoreCase) ? new ClaudeModel(string.Empty, Newest) : default;
        }

        var family = match.Groups["family"].Success ? match.Groups["family"] : match.Groups["familyAfter"];
        return new ClaudeModel(family.Value.ToLowerInvariant(), Number(match.Groups["major"], match.Groups["minor"]));
    }

    public bool IsClaude => _family is not null;

    /// <summary>Whether this is a Claude model of the given version or an earlier one.</summary>
    public bool IsUpTo(int major, int minor) => IsClaude && _version <= Number(major, minor);

    /// <summary>Whether <c>temperature</c>, <c>top_p</c> and <c>top_k</c> can be set.</summary>
    public bool TakesSampling => !IsClaude || IsUpTo(4, 6);

    /// <summary>Whether a request can force a tool to be used: <c>any</c> or a named one in <c>tool_choice</c>.</summary>
    public bool CanBeForcedToUseTools => !IsClaude || IsUpTo(5, _family == "haiku" ? 5 : 0);

    /// <summary>Whether thinking can be turned off. Fable and Mythos always think, and the others do from the version that cannot be forced to use tools.</summary>
    public bool CanStopThinking => _family is not ("fable" or "mythos") && CanBeForcedToUseTools;

    /// <summary>
    /// The limit on output tokens for a client that sets none, since the Messages API requires one. The thinking counts towards it, and Claude 5 thinks
    /// unless it is told not to. Models before 3.7 cannot write more than 4,096 or 8,192 tokens.
    /// </summary>
    public int DefaultMaxTokens => IsClaude && !IsUpTo(3, 5) ? 16_000 : 4_096;

    /// <summary>
    /// The model's <c>effort</c> for an OpenAI <c>reasoning_effort</c>: the lowest for <c>none</c> and <c>minimal</c>, and the highest it has for one
    /// above that. Null when the model has no effort setting.
    /// </summary>
    public string? Effort(string reasoningEffort)
    {
        var effort = reasoningEffort is "none" or "minimal" ? "low" : reasoningEffort;
        if (!IsUpTo(4, 6))
        {
            return effort;
        }

        if (!IsUpTo(4, 5))
        {
            return effort == "xhigh" ? "high" : effort;
        }

        // Of the 4.5 models only Opus has the setting, without the two highest levels.
        return _family == "opus" && !IsUpTo(4, 4) ? effort is "xhigh" or "max" ? "high" : effort : null;
    }

    private static int Number(Group major, Group minor) =>
        Number(int.Parse(major.ValueSpan, CultureInfo.InvariantCulture), minor.Success ? int.Parse(minor.ValueSpan, CultureInfo.InvariantCulture) : 0);

    private static int Number(int major, int minor) => (100 * major) + minor;

    /// <summary>
    /// <c>claude-opus-4-6-v1</c>, <c>claude-sonnet-4-20250514-v1:0</c>, <c>claude-haiku-4-5@20251001</c>, <c>claude-3-5-haiku-20241022</c>: a version
    /// has one or two digits, a date eight.
    /// </summary>
    [GeneratedRegex(@"claude-((?<family>[a-z]+)-)?(?<major>\d{1,2})([-.](?<minor>\d{1,2}))?(?!\d)(-(?<familyAfter>[a-z]+))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();
}

using System.Collections.Frozen;

namespace Fors.Domain.Providers;

/// <summary>
/// The beta features of Anthropic's API (<c>anthropic-beta</c>) that a client may turn on. A beta opens fields of the body, and some of them
/// reach past what a key may do: another model than the one asked for, tools that Anthropic runs, conversations it keeps, or prices and
/// tokens that the cost does not show. So only the families below are passed on, in any dated version; one that is not known here is left out.
/// </summary>
public static class AnthropicBetas
{
    /// <summary>More than a client has use for, and a bound on what is sent to the provider.</summary>
    private const int MaxBetas = 50;

    private enum Needs
    {
        Nothing,
        ProviderTools,
        ProviderStorage,
    }

    private static readonly FrozenDictionary<string, Needs> Families = new Dictionary<string, Needs>(StringComparer.Ordinal)
    {
        // Sent by Claude Code.
        ["claude-code"] = Needs.Nothing,
        ["interleaved-thinking"] = Needs.Nothing,
        ["context-management"] = Needs.Nothing,
        ["context-1m"] = Needs.Nothing,
        ["effort"] = Needs.Nothing,
        ["per-turn-control"] = Needs.Nothing,
        ["mid-conversation-tool-changes"] = Needs.Nothing, // only names tools of the request's own list, unlike inline-tools
        ["thinking-token-count"] = Needs.Nothing,
        ["advanced-tool-use"] = Needs.Nothing,
        ["structured-outputs"] = Needs.Nothing,
        ["extended-cache-ttl"] = Needs.Nothing,
        ["dangerous-tool-use"] = Needs.Nothing, // the safety review of Claude Code's auto mode
        ["afk-mode"] = Needs.Nothing,

        ["mid-conversation-system-clear-at"] = Needs.Nothing,
        ["mid-conversation-output-config"] = Needs.Nothing,
        ["thinking-display-updates"] = Needs.Nothing,
        ["fine-grained-tool-streaming"] = Needs.Nothing,
        ["token-efficient-tools"] = Needs.Nothing,
        ["task-budgets"] = Needs.Nothing,
        ["output-128k"] = Needs.Nothing,
        ["output-300k"] = Needs.Nothing,
        ["computer-use"] = Needs.Nothing,

        ["inline-tools"] = Needs.ProviderTools, // defines tools, also Anthropic's own, inside messages
        ["mcp-client"] = Needs.ProviderTools,
        ["code-execution"] = Needs.ProviderTools,

        ["files-api"] = Needs.ProviderStorage,
        ["message-threads"] = Needs.ProviderStorage,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Needs>.AlternateLookup<ReadOnlySpan<char>> FamiliesByName = Families.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>
    /// The betas of <paramref name="headers"/> (each a comma-separated list) that the key may use, as one header value; null when there are none.
    /// <paramref name="leftOut"/> gets the others.
    /// </summary>
    public static string? Select(IEnumerable<string?> headers, bool allowTools, bool allowStorage, ICollection<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(leftOut);
        List<string>? selected = null;
        foreach (var header in headers)
        {
            foreach (var beta in (header ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!IsAllowed(beta, allowTools, allowStorage) || selected?.Count >= MaxBetas)
                {
                    leftOut.Add(beta);
                }
                else if (selected?.Contains(beta) != true)
                {
                    (selected ??= []).Add(beta);
                }
            }
        }

        return selected is null ? null : string.Join(',', selected);
    }

    private static bool IsAllowed(string beta, bool allowTools, bool allowStorage) =>
        FamiliesByName.TryGetValue(Family(beta), out var needs) && needs switch
        {
            Needs.ProviderTools => allowTools,
            Needs.ProviderStorage => allowStorage,
            _ => true,
        };

    /// <summary>The name without its date (<c>-2025-06-27</c> or <c>-20250219</c>); empty when it has none.</summary>
    private static ReadOnlySpan<char> Family(ReadOnlySpan<char> beta)
    {
        if (EndsWith(beta, "-0000-00-00"))
        {
            return beta[..^11];
        }

        return EndsWith(beta, "-00000000") ? beta[..^9] : default;

        static bool EndsWith(ReadOnlySpan<char> value, ReadOnlySpan<char> pattern)
        {
            if (value.Length <= pattern.Length)
            {
                return false;
            }

            var end = value[^pattern.Length..];
            for (var i = 0; i < pattern.Length; i++)
            {
                if (pattern[i] == '0' ? !char.IsAsciiDigit(end[i]) : end[i] != pattern[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}

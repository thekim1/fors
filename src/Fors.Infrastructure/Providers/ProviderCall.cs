using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// One upstream call attempt. <see cref="Body"/> is already rewritten for the target deployment; for an upload it holds the
/// form's text fields and <see cref="Upload"/> the files. <see cref="StreamStartTimeout"/> is how long a stream may take to send
/// its first event; zero for no limit of its own. <see cref="StreamIdleTimeout"/> is how long it may send nothing at all, from its headers on;
/// zero for no limit. A complete answer larger than <see cref="MaxAnswerBytes"/> is a failure. <see cref="PolicyParameters"/> names the parameters of
/// the body that the key's or team's request policy set, not the client. <see cref="Ignored"/> gets the names of those that the model does not have and
/// that the adapter therefore left out. <see cref="Anthropic"/> is what a client of the Messages API asked for outside the body.
/// </summary>
public sealed record ProviderCall(
    ProviderAccount Provider,
    ModelDeployment Deployment,
    GatewayEndpoint Endpoint,
    JsonObject Body,
    bool Stream,
    string? Credential,
    bool ClientRequestedStreamUsage,
    UploadedFiles? Upload = null,
    PromptCacheMode PromptCaching = PromptCacheMode.Off,
    TimeSpan StreamStartTimeout = default,
    TimeSpan StreamIdleTimeout = default,
    int MaxAnswerBytes = ProviderCall.DefaultMaxAnswerBytes,
    IReadOnlySet<string>? PolicyParameters = null,
    ISet<string>? Ignored = null,
    AnthropicRequestOptions? Anthropic = null)
{
    /// <summary>Room for ten large pictures as base64.</summary>
    public const int DefaultMaxAnswerBytes = 256 * 1024 * 1024;
}

/// <summary>
/// Prompt-cache markers the gateway adds when it translates an OpenAI-format request for Anthropic (a client using
/// the OpenAI SDK cannot add them). Cached input costs a tenth of normal input on a later hit and 1.25 times on the
/// write. Prompts below Anthropic's minimum (1 024 tokens; 2 048 for Haiku) are not cached and not charged extra.
/// </summary>
public enum PromptCacheMode
{
    /// <summary>No markers.</summary>
    Off = 0,

    /// <summary>The tool definitions and the system prompt, which an application repeats on every request.</summary>
    Static = 1,

    /// <summary>Also the conversation so far, so the next turn of a chat reads it from the cache.</summary>
    Conversation = 2,
}

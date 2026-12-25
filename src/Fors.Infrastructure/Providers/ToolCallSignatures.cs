using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// The thought signatures of Google's models, which a tool call carries in <c>extra_content.google.thought_signature</c>. The client gets them with
/// the answer and sends them back with the conversation.
/// </summary>
internal static class ToolCallSignatures
{
    /// <summary>What Google documents for a tool call that did not come from the model, or whose signature is lost.</summary>
    internal const string None = "skip_thought_signature_validator";

    private const string Field = "extra_content";

    /// <summary>
    /// Gemini 3 and later give each step of tool calls a signature and want it back while the turn lasts, that is after the last user message. A client
    /// may have dropped it, and a call by another provider's model never had one. Without a signature Google refuses the request, so the first call
    /// of the message gets <see cref="None"/>; the model then goes on without its earlier thoughts.
    /// </summary>
    public static void AddMissing(JsonArray messages, TemporaryChanges changes)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(changes);
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i] is not JsonObject message)
            {
                continue;
            }

            if (ChatContent.IsText(message["role"], "user"))
            {
                return;
            }

            if (message["tool_calls"] is not JsonArray { Count: > 0 } calls || calls[0] is not JsonObject call)
            {
                continue;
            }

            if (call[Field] is not JsonObject extra)
            {
                changes.Set(call, Field, new JsonObject { ["google"] = new JsonObject { ["thought_signature"] = None } });
            }
            else if (extra["google"] is not JsonObject google)
            {
                changes.Set(extra, "google", new JsonObject { ["thought_signature"] = None });
            }
            else if (google["thought_signature"] is null)
            {
                changes.Set(google, "thought_signature", None);
            }
        }
    }

    /// <summary>Whether a provider refused the request for the field the signatures are in.</summary>
    public static bool IsRefusal(ProviderFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.StatusCode == 400 && failure.Body?.Contains(Field, StringComparison.Ordinal) == true;
    }

    /// <summary>Takes the signatures out of a conversation. False when it has none.</summary>
    public static bool Remove(JsonObject chat, TemporaryChanges changes)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(changes);
        var found = false;
        foreach (var message in (chat["messages"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            foreach (var call in (message["tool_calls"] as JsonArray)?.OfType<JsonObject>().Append(message) ?? [message])
            {
                if (call.ContainsKey(Field))
                {
                    changes.Remove(call, Field);
                    found = true;
                }
            }
        }

        return found;
    }
}

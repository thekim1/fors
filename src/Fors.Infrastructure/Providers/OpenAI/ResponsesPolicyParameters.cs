using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Requests;

namespace Fors.Infrastructure.Providers.OpenAI;

/// <summary>
/// The parameters that a key's or team's request policy added to a client's own Responses request. What the client sent goes on as it is, but a policy
/// is written once for every model of the key, and mostly in the words of Chat Completions. What the model does not take of it is left out: the client
/// did not ask for it and could not help the refusal. A setting that the Responses API has by another name is already in its place
/// (<see cref="RequestPolicies.Apply"/>).
/// </summary>
internal static class ResponsesPolicyParameters
{
    /// <summary>What OpenAI has in Chat Completions but not in the Responses API. A server of open models may have it there too, and answers for itself.</summary>
    private static readonly FrozenSet<string> OnlyInChatCompletions = FrozenSet.Create(StringComparer.Ordinal,
        "audio", "frequency_penalty", "function_call", "functions", "logit_bias", "logprobs", "modalities", "n", "prediction", "presence_penalty", "seed", "stop");

    /// <summary>Those of the names that the policy set in <paramref name="body"/> that the model does not take. Null when it takes them all.</summary>
    public static IReadOnlySet<string>? NotTaken(JsonObject body, ProviderCall call)
    {
        if (call.PolicyParameters is not { Count: > 0 } written)
        {
            return null;
        }

        var openAI = call.Provider.Type is ProviderType.OpenAI or ProviderType.AzureOpenAI or ProviderType.AzureAIFoundry or ProviderType.AmazonBedrock;
        var reasoning = call.Deployment.ParameterProfile == ParameterProfile.OpenAIReasoning;
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in written)
        {
            if ((openAI && OnlyInChatCompletions.Contains(name)) || (reasoning && RequestRewriter.IsRefusedByReasoningModels(name)))
            {
                result.Add(name);
                if (body[name] is { } value && !ChatParameters.IsDefault(name, value))
                {
                    call.Ignored?.Add(name);
                }
            }
        }

        return result.Count > 0 ? result : null;
    }
}

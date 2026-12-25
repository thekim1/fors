using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Gateway.Tests;

/// <summary>What is left out of a client's own Responses request, of the parameters that a request policy added to it.</summary>
public sealed class ResponsesPolicyParametersTests
{
    private const string Chat = """{"frequency_penalty":0.5,"logprobs":true,"n":2,"presence_penalty":0.5,"seed":1,"stop":"X"}""";

    [Theory]
    // OpenAI's own service, wherever it runs, has no such settings in this API.
    [InlineData(ProviderType.OpenAI, ParameterProfile.Standard, Chat, "frequency_penalty logprobs n presence_penalty seed stop")]
    [InlineData(ProviderType.AzureOpenAI, ParameterProfile.Standard, Chat, "frequency_penalty logprobs n presence_penalty seed stop")]
    [InlineData(ProviderType.AzureAIFoundry, ParameterProfile.Standard, Chat, "frequency_penalty logprobs n presence_penalty seed stop")]
    [InlineData(ProviderType.AmazonBedrock, ParameterProfile.Standard, Chat, "frequency_penalty logprobs n presence_penalty seed stop")]
    // vLLM and others have some of them, and answer for themselves.
    [InlineData(ProviderType.OpenAICompatible, ParameterProfile.Standard, Chat, "")]
    [InlineData(ProviderType.Ollama, ParameterProfile.Standard, Chat, "")]
    // What the API has: for the model to take, unless it is a reasoning model.
    [InlineData(ProviderType.OpenAI, ParameterProfile.Standard, """{"temperature":0.2,"top_p":0.9,"user":"u","service_tier":"flex"}""", "")]
    [InlineData(ProviderType.OpenAI, ParameterProfile.OpenAIReasoning, """{"temperature":0.2,"top_p":0.9,"top_logprobs":2,"user":"u","something_new":1}""", "temperature top_logprobs top_p")]
    [InlineData(ProviderType.OpenAICompatible, ParameterProfile.OpenAIReasoning, """{"temperature":0.2,"seed":1}""", "temperature")]
    public void Leaves_out_what_the_model_does_not_take(ProviderType type, ParameterProfile profile, string settings, string expected)
    {
        var body = JsonNode.Parse(settings)!.AsObject();
        var call = Call(type, profile, body, body.Select(p => p.Key).ToHashSet());

        string.Join(' ', (ResponsesPolicyParameters.NotTaken(body, call) ?? new HashSet<string>()).Order(StringComparer.Ordinal)).ShouldBe(expected);
        string.Join(' ', call.Ignored!.Order(StringComparer.Ordinal)).ShouldBe(expected);
        body.ToJsonString().ShouldBe(settings); // the next target gets the request as it was
    }

    [Fact]
    public void Names_only_what_would_have_changed_the_answer()
    {
        var body = JsonNode.Parse("""{"n":1,"temperature":1,"frequency_penalty":0,"seed":1}""")!.AsObject();
        var call = Call(ProviderType.OpenAI, ParameterProfile.OpenAIReasoning, body, body.Select(p => p.Key).ToHashSet());

        ResponsesPolicyParameters.NotTaken(body, call)!.Count.ShouldBe(4);
        call.Ignored.ShouldBe(["seed"]);
    }

    /// <summary>The refusal of a parameter tells the client more than an answer without it.</summary>
    [Fact]
    public void What_the_client_sent_itself_goes_on()
    {
        var body = JsonNode.Parse(Chat)!.AsObject();
        ResponsesPolicyParameters.NotTaken(body, Call(ProviderType.OpenAI, ParameterProfile.OpenAIReasoning, body, ["user"])).ShouldBeNull();
        ResponsesPolicyParameters.NotTaken(body, Call(ProviderType.OpenAI, ParameterProfile.OpenAIReasoning, body, null)).ShouldBeNull();
    }

    private static ProviderCall Call(ProviderType type, ParameterProfile profile, JsonObject body, HashSet<string>? written) => new(
        new ProviderAccount { Name = "test", Type = type, BaseUrl = "https://provider.example.com/v1" },
        new ModelDeployment { Name = "test", UpstreamModel = "gpt", ParameterProfile = profile },
        GatewayEndpoint.Responses, body, false, null, false, PolicyParameters: written, Ignored: new HashSet<string>());
}

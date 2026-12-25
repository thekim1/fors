using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Gateway.Tests;

/// <summary>What is left out of a client's own Messages request, of the parameters that a request policy added to it.</summary>
public sealed class MessagesPolicyParametersTests
{
    [Theory]
    // Up to 4.6: at most 1, not with top_p, and not while the model thinks. What the client chose itself goes first.
    [InlineData("claude-sonnet-4-6", """{"temperature":0.2,"top_k":40}""", "temperature top_k", "")]
    [InlineData("claude-sonnet-4-6", """{"temperature":1.5}""", "temperature", "temperature")]
    [InlineData("claude-sonnet-4-6", """{"temperature":0.2,"top_p":0.9}""", "temperature top_p", "top_p")]
    [InlineData("claude-sonnet-4-6", """{"temperature":0.2,"top_p":0.9}""", "temperature", "temperature")]
    [InlineData("claude-sonnet-4-6", """{"temperature":0.2,"top_p":0.9}""", "top_p", "top_p")]
    [InlineData("claude-sonnet-4-6", """{"thinking":{"type":"adaptive"},"temperature":0.2,"top_k":40}""", "temperature top_k", "temperature, top_k")]
    [InlineData("claude-sonnet-4-6", """{"thinking":{"type":"disabled"},"temperature":0.2}""", "temperature", "")]
    [InlineData("claude-opus-5-6", """{"temperature":0.2,"top_p":0.9,"top_k":40}""", "temperature top_p top_k", "temperature, top_k, top_p")]
    // What only Chat Completions has.
    [InlineData("claude-opus-5-6", """{"frequency_penalty":0.5,"reasoning_effort":"low","user":"u","stop":"X"}""", "frequency_penalty reasoning_effort user stop", "frequency_penalty, reasoning_effort, stop, user")]
    [InlineData("claude-opus-5-6", """{"chat_template_kwargs":{"enable_thinking":false}}""", "chat_template_kwargs", "chat_template_kwargs")]
    // The same name, but another meaning.
    [InlineData("claude-opus-5-6", """{"service_tier":"flex","metadata":{"case":"1"}}""", "service_tier metadata", "metadata, service_tier")]
    [InlineData("claude-opus-5-6", """{"service_tier":"standard_only","metadata":{"user_id":"u"}}""", "service_tier metadata", "")]
    // Anthropic's own: for the model, or with a refusal that tells the administrator.
    [InlineData("claude-opus-5-6", """{"thinking":{"type":"disabled"}}""", "thinking", "thinking")]
    [InlineData("claude-opus-5", """{"thinking":{"type":"disabled"}}""", "thinking", "")]
    [InlineData("claude-opus-5-6", """{"thinking":{"type":"adaptive"},"output_config":{"effort":"low"},"something_new":1}""", "thinking output_config something_new", "")]
    // Nothing is known about another model, and nothing is touched that the client sent itself.
    [InlineData("our-deployment", """{"temperature":0.2,"frequency_penalty":0.5}""", "temperature frequency_penalty", "")]
    [InlineData("claude-opus-5-6", """{"temperature":0.2,"frequency_penalty":0.5}""", "", "")]
    [InlineData("claude-opus-5-6", """{"thinking":5,"temperature":0.2}""", "temperature", "temperature")]
    public void Leaves_out_what_the_model_does_not_take(string model, string body, string written, string expected) =>
        string.Join(", ", (MessagesPolicyParameters.NotTaken(JsonNode.Parse(body)!.AsObject(), written.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(), model) ?? new HashSet<string>()).Order(StringComparer.Ordinal))
            .ShouldBe(expected);

    [Fact]
    public void Without_a_policy_there_is_nothing_to_leave_out() =>
        MessagesPolicyParameters.NotTaken(new JsonObject { ["temperature"] = 0.2 }, null, "claude-opus-5-6").ShouldBeNull();
}

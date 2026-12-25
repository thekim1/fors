using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Gateway.Tests;

/// <summary>
/// Chat Completions to a Claude model and back, against the files in <c>Golden/claude</c> (<see cref="GoldenFiles"/>). What is refused is below;
/// the table of both is in docs/calling-the-gateway.md.
/// </summary>
public sealed class ClaudeTranslationTests
{
    private const long Created = 1700000000;
    private static readonly GoldenFiles Golden = new("claude");

    public static TheoryData<string> Requests => Golden.Cases("requests");
    public static TheoryData<string> Answers => Golden.Cases("answers");
    public static TheoryData<string> Errors => Golden.Cases("errors");
    public static TheoryData<string> Streams => Golden.Cases("streams");

    [Theory]
    [MemberData(nameof(Requests))]
    public Task Request(string name) => Golden.CheckAsync("requests", name, "messages", golden =>
    {
        var caching = golden["promptCaching"] is { } mode ? Enum.Parse<PromptCacheMode>(mode.GetValue<string>()) : PromptCacheMode.Off;
        var chat = golden["chatCompletions"]!.AsObject();
        var before = chat.ToJsonString();
        var translated = AnthropicRequestTranslator.Translate(chat, "claude-x", caching);
        chat.ToJsonString().ShouldBe(before, "the next target of the alias gets the same request");
        return translated;
    });

    [Theory]
    [MemberData(nameof(Answers))]
    public Task Answer(string name) => Golden.CheckAsync("answers", name, "chatCompletions", golden => AnthropicTranslator.ToChatCompletion(golden["messages"]!.AsObject(), Created));

    [Theory]
    [MemberData(nameof(Errors))]
    public Task Error(string name) => Golden.CheckAsync("errors", name, "chatCompletions", golden =>
        JsonNode.Parse(AnthropicTranslator.ToOpenAIError(golden["messages"] is JsonValue text ? text.GetValue<string>() : golden["messages"]!.ToJsonString()))!);

    /// <summary>The events as the provider sends them, a divider, and the events the client gets.</summary>
    [Theory]
    [MemberData(nameof(Streams))]
    public Task Stream(string name) =>
        Golden.CheckStreamAsync(name, GoldenFiles.ServerSentEvents, new AnthropicStreamTranslator(new UsageAccumulator(), includeUsage: true, Created).Translate);

    [Theory]
    // Parameters that would change the answer.
    [InlineData("n", "2", "n")]
    [InlineData("n", "\"1\"", "n")]
    [InlineData("frequency_penalty", "0.5", "frequency_penalty")]
    [InlineData("presence_penalty", "-1", "presence_penalty")]
    [InlineData("logit_bias", """{"1734":-100}""", "logit_bias")]
    [InlineData("logprobs", "true", "logprobs")]
    [InlineData("top_logprobs", "3", "top_logprobs")]
    [InlineData("modalities", """["text","audio"]""", "modalities")]
    [InlineData("audio", """{"voice":"alloy","format":"wav"}""", "audio")]
    [InlineData("verbosity", "\"low\"", "verbosity")]
    [InlineData("web_search_options", "{}", "web_search_options")]
    [InlineData("functions", """[{"name":"f"}]""", "functions")]
    [InlineData("function_call", "\"auto\"", "function_call")]
    [InlineData("chat_template_kwargs", """{"enable_thinking":false}""", "chat_template_kwargs")]
    [InlineData("response_format", """{"type":"json_object"}""", "response_format.type")]
    [InlineData("response_format", """{"type":"grammar"}""", "response_format.type")]
    [InlineData("tools", """[{"type":"custom","custom":{"name":"sql"}}]""", "tools[0].type")]
    [InlineData("tool_choice", """{"type":"allowed_tools","allowed_tools":{"mode":"auto","tools":[]}}""", "tool_choice")]
    public void Unsupported_parameter_is_refused_by_name(string parameter, string value, string param) =>
        Refused(With(parameter, value), "unsupported_parameter", param);

    [Theory]
    [InlineData("""{"role":"user","content":[{"type":"text","text":"Hej"},{"type":"input_audio","input_audio":{"data":"YWJj","format":"wav"}}]}""", "content[1].type", "audio")]
    [InlineData("""{"role":"user","content":[{"type":"video_url","video_url":{"url":"https://x/a.mp4"}}]}""", "content[0].type", "video")]
    [InlineData("""{"role":"user","content":[{"type":"something_new"}]}""", "content[0].type", "something_new")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"file_id":"file-abc"}}]}""", "content[0].file.file_id", "file_data")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.docx","file_data":"data:application/vnd.openxmlformats-officedocument.wordprocessingml.document;base64,UEs="}}]}""", "content[0].file.file_data", "wordprocessingml")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.docx","file_data":"UEs="}}]}""", "content[0].file.file_data", ".docx")]
    [InlineData("""{"role":"system","content":[{"type":"image_url","image_url":{"url":"https://x/a.png"}}]}""", "content[0].type", "image_url")]
    [InlineData("""{"role":"assistant","content":[{"type":"image_url","image_url":{"url":"https://x/a.png"}}]}""", "content[0].type", "image_url")]
    [InlineData("""{"role":"assistant","audio":{"id":"audio_1"}}""", "audio", "audio")]
    [InlineData("""{"role":"assistant","function_call":{"name":"f","arguments":"{}"}}""", "function_call", "tool_calls")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","type":"custom","custom":{"name":"sql","input":"x"}}]}""", "tool_calls[0].type", "function")]
    [InlineData("""{"role":"tool","tool_call_id":"c","content":[{"type":"input_audio","input_audio":{"data":"YWJj","format":"wav"}}]}""", "content[0].type", "audio")]
    [InlineData("""{"role":"function","name":"f","content":"Result"}""", "role", "tool")]
    public void Unsupported_content_is_refused_by_name(string message, string param, string mentions) =>
        Refused(Ending(message), "unsupported_content", "messages[1]." + param).Message.ShouldContain(mentions);

    [Theory]
    [InlineData("""{"content":"Hej"}""", ".role")]
    [InlineData("""{"role":1,"content":"Hej"}""", ".role")]
    [InlineData("""{"role":"operator","content":"Hej"}""", ".role")]
    [InlineData("\"Hej\"", "")]
    [InlineData("null", "")]
    [InlineData("""{"role":"user"}""", ".content")]
    [InlineData("""{"role":"user","content":[]}""", ".content")]
    [InlineData("""{"role":"user","content":5}""", ".content")]
    [InlineData("""{"role":"system","content":{"text":"Hej"}}""", ".content")]
    [InlineData("""{"role":"user","content":["Hej"]}""", ".content[0]")]
    [InlineData("""{"role":"user","content":[{"text":"Hej"}]}""", ".content[0].type")]
    [InlineData("""{"role":"user","content":[{"type":5,"text":"Hej"}]}""", ".content[0].type")]
    [InlineData("""{"role":"user","content":[{"type":"text","text":5}]}""", ".content[0].text")]
    [InlineData("""{"role":"user","content":[{"type":"text"}]}""", ".content[0].text")]
    [InlineData("""{"role":"user","content":[{"type":"image_url"}]}""", ".content[0].image_url")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{}}]}""", ".content[0].image_url.url")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":7}}]}""", ".content[0].image_url.url")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image/png,abc"}}]}""", ".content[0].image_url.url")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image/png;base64"}}]}""", ".content[0].image_url.url")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":"JVBERi0="}]}""", ".content[0].file")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.pdf"}}]}""", ".content[0].file.file_data")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.txt","file_data":"å"}}]}""", ".content[0].file.file_data")]
    [InlineData("""{"role":"assistant","tool_calls":{"id":"c"}}""", ".tool_calls")]
    [InlineData("""{"role":"assistant","tool_calls":["c"]}""", ".tool_calls[0]")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c"}]}""", ".tool_calls[0].function")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"f","arguments":"[1,2]"}}]}""", ".tool_calls[0].function.arguments")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"f","arguments":"{\"a\":"}}]}""", ".tool_calls[0].function.arguments")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"f","arguments":3}}]}""", ".tool_calls[0].function.arguments")]
    public void Message_of_the_wrong_shape_is_refused_with_its_path(string message, string path) =>
        Refused(Ending(message), "invalid_request", "messages[1]" + path).IsInvalid.ShouldBeTrue();

    [Theory]
    [InlineData("messages", "null", "messages")]
    [InlineData("messages", "\"Hej\"", "messages")]
    [InlineData("stream", "\"yes\"", "stream")]
    [InlineData("stop", "5", "stop")]
    [InlineData("tools", "{}", "tools")]
    [InlineData("tools", """["f"]""", "tools[0]")]
    [InlineData("tools", """[{"type":"function"}]""", "tools[0].function")]
    [InlineData("tool_choice", "\"sometimes\"", "tool_choice")]
    [InlineData("tool_choice", "5", "tool_choice")]
    [InlineData("parallel_tool_calls", "\"false\"", "parallel_tool_calls")]
    [InlineData("reasoning_effort", "2", "reasoning_effort")]
    [InlineData("response_format", "\"json\"", "response_format")]
    [InlineData("response_format", "{}", "response_format.type")]
    [InlineData("response_format", """{"type":"json_schema"}""", "response_format.json_schema")]
    [InlineData("response_format", """{"type":"json_schema","json_schema":{"name":"x"}}""", "response_format.json_schema.schema")]
    public void Parameter_of_the_wrong_type_is_refused_with_its_path(string parameter, string value, string param) =>
        Refused(With(parameter, value), "invalid_request", param);

    /// <summary>What an SDK writes out although the caller did not set it.</summary>
    [Theory]
    [InlineData("n", "1")]
    [InlineData("n", "null")]
    [InlineData("frequency_penalty", "0")]
    [InlineData("presence_penalty", "0.0")]
    [InlineData("logprobs", "false")]
    [InlineData("top_logprobs", "0")]
    [InlineData("logit_bias", "{}")]
    [InlineData("functions", "[]")]
    [InlineData("modalities", """["text"]""")]
    [InlineData("verbosity", "\"medium\"")]
    [InlineData("response_format", """{"type":"text"}""")]
    [InlineData("parallel_tool_calls", "true")]
    public void Default_value_changes_nothing(string parameter, string value) =>
        AnthropicRequestTranslator.Translate(With(parameter, value), "claude-x").ToJsonString()
            .ShouldBe(AnthropicRequestTranslator.Translate(With("model", "\"alias\""), "claude-x").ToJsonString());

    private static RequestTranslationException Refused(JsonObject chat, string code, string param)
    {
        var refusal = Should.Throw<RequestTranslationException>(() => AnthropicRequestTranslator.Translate(chat, "claude-x"));
        refusal.Code.ShouldBe(code);
        refusal.Param.ShouldBe(param);
        return refusal;
    }

    private static JsonObject With(string parameter, string value)
    {
        var chat = JsonNode.Parse("""{"model":"alias","messages":[{"role":"user","content":"Hej"}]}""")!.AsObject();
        chat[parameter] = JsonNode.Parse(value);
        return chat;
    }

    /// <summary>A conversation that ends with <paramref name="message"/>, which becomes <c>messages[1]</c>.</summary>
    private static JsonObject Ending(string message) =>
        JsonNode.Parse($$"""{"model":"alias","messages":[{"role":"user","content":"Hej"},{{message}}]}""")!.AsObject();
}

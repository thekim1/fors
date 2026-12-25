using System.Text.Json.Nodes;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Amazon;

namespace Fors.Gateway.Tests;

/// <summary>
/// Chat Completions to Amazon Bedrock's Converse API and back, against the files in <c>Golden/converse</c> (<see cref="GoldenFiles"/>). What is
/// left out and what is refused is below; the table is in docs/calling-the-gateway.md.
/// </summary>
public sealed class ConverseTranslationTests
{
    private const long Created = 1700000000;
    private static readonly GoldenFiles Golden = new("converse");

    public static TheoryData<string> Requests => Golden.Cases("requests");
    public static TheoryData<string> Answers => Golden.Cases("answers");
    public static TheoryData<string> Streams => Golden.Cases("streams");

    [Theory]
    [MemberData(nameof(Requests))]
    public Task Request(string name) => Golden.CheckAsync("requests", name, "converse", golden =>
    {
        var chat = golden["chatCompletions"]!.AsObject();
        var before = chat.ToJsonString();
        var translated = ConverseRequestTranslator.Translate(chat);
        chat.ToJsonString().ShouldBe(before, "the next target of the alias gets the same request");
        return translated;
    });

    [Theory]
    [MemberData(nameof(Answers))]
    public Task Answer(string name) =>
        Golden.CheckAsync("answers", name, "chatCompletions", golden => ConverseAnswer.ToChatCompletion(golden["converse"]!.AsObject(), "chatcmpl-1", "eu.amazon.nova-x", Created));

    [Theory]
    [MemberData(nameof(Streams))]
    public Task Stream(string name) =>
        Golden.CheckStreamAsync(name, GoldenFiles.ServerSentEvents, new ConverseStreamTranslator(new UsageAccumulator(), includeUsage: true, "chatcmpl-1", "eu.amazon.nova-x", Created).Translate);

    [Fact]
    public void Usage_counts_cached_input_once()
    {
        var usage = new UsageAccumulator();
        var translator = new ConverseStreamTranslator(usage, includeUsage: false, "chatcmpl-1", "m", Created);
        translator.Translate(new SseEvent("metadata", """{"usage":{"inputTokens":10,"outputTokens":12,"totalTokens":29,"cacheReadInputTokens":5,"cacheWriteInputTokens":2}}"""))
            .Select(e => e.Data).ShouldBe([SseEvent.Done]); // the client did not ask for the usage
        usage.ToTokenUsage(99).ShouldBe(new TokenUsage(17, 5, 12, CacheWriteInputTokens: 2));
    }

    /// <summary>The answer is of the same kind without them, so the request is not stopped. The client is told which they were.</summary>
    [Theory]
    [InlineData("top_k", "5")]
    [InlineData("frequency_penalty", "0.5")]
    [InlineData("presence_penalty", "-1")]
    [InlineData("logit_bias", """{"1734":-100}""")]
    [InlineData("logprobs", "true")]
    [InlineData("top_logprobs", "3")]
    [InlineData("audio", """{"voice":"alloy","format":"wav"}""")]
    [InlineData("verbosity", "\"low\"")]
    [InlineData("seed", "7")]
    [InlineData("reasoning_effort", "\"none\"")]
    [InlineData("something_new", "1")]
    [InlineData("parallel_tool_calls", "false", false)] // there are no tools to call
    [InlineData("parallel_tool_calls", "true", false)]
    [InlineData("frequency_penalty", "0", false)]
    public void Parameter_without_a_counterpart_is_left_out_and_named(string parameter, string value, bool named = true)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        ConverseRequestTranslator.Translate(With(parameter, value), ignored).ToJsonString()
            .ShouldBe(ConverseRequestTranslator.Translate(With("model", "\"alias\"")).ToJsonString());
        ignored.ShouldBe(named ? [parameter] : []);
    }

    [Theory]
    [InlineData("n", "2", "n")]
    [InlineData("modalities", """["text","audio"]""", "modalities")]
    [InlineData("web_search_options", "{}", "web_search_options")]
    [InlineData("functions", """[{"name":"f"}]""", "functions")]
    [InlineData("function_call", "\"auto\"", "function_call")]
    [InlineData("response_format", """{"type":"grammar"}""", "response_format.type")]
    [InlineData("tools", """[{"type":"custom","custom":{"name":"sql"}}]""", "tools[0].type")]
    [InlineData("tool_choice", """{"type":"allowed_tools","allowed_tools":{"mode":"auto","tools":[]}}""", "tool_choice")]
    public void Unsupported_parameter_is_refused_by_name(string parameter, string value, string param) =>
        Refused(With(parameter, value), "unsupported_parameter", param);

    [Fact]
    public void One_tool_call_at_a_time_is_refused_when_there_are_tools()
    {
        var chat = With("tools", """[{"type":"function","function":{"name":"f"}}]""");
        chat["parallel_tool_calls"] = false;
        Refused(chat, "unsupported_parameter", "parallel_tool_calls");
    }

    [Fact]
    public void No_tools_cannot_be_asked_for_once_tools_were_used() => Refused(JsonNode.Parse("""
        {"messages":[{"role":"user","content":"Hej"},{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"f","arguments":"{}"}}]},{"role":"tool","tool_call_id":"c","content":"x"}],
         "tools":[{"type":"function","function":{"name":"f"}}],"tool_choice":"none"}
        """)!.AsObject(), "unsupported_parameter", "tool_choice");

    [Theory]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":"https://x/a.png"}}]}""", "content[0].image_url.url", "cannot fetch")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image/tiff;base64,YWJj"}}]}""", "content[0].image_url.url", "PNG")]
    [InlineData("""{"role":"user","content":[{"type":"video_url","video_url":{"url":"https://x/a.mp4"}}]}""", "content[0].type", "video_url")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"file_id":"file-abc"}}]}""", "content[0].file.file_id", "file_data")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.zip","file_data":"data:application/zip;base64,UEs="}}]}""", "content[0].file.file_data", "PDF")]
    [InlineData("""{"role":"system","content":[{"type":"image_url","image_url":{"url":"data:image/png;base64,YWJj"}}]}""", "content[0].type", "image_url")]
    [InlineData("""{"role":"assistant","audio":{"id":"audio_1"}}""", "audio", "audio")]
    [InlineData("""{"role":"assistant","function_call":{"name":"f","arguments":"{}"}}""", "function_call", "function_call")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","type":"custom","custom":{"name":"sql","input":"x"}}]}""", "tool_calls[0].type", "function")]
    [InlineData("""{"role":"function","name":"f","content":"Result"}""", "role", "tool")]
    public void Unsupported_content_is_refused_by_name(string message, string param, string mentions) =>
        Refused(Ending(message), "unsupported_content", "messages[1]." + param).Message.ShouldContain(mentions);

    [Theory]
    [InlineData("""{"content":"Hej"}""", ".role")]
    [InlineData("""{"role":"operator","content":"Hej"}""", ".role")]
    [InlineData("null", "")]
    [InlineData("""{"role":"user"}""", ".content")]
    [InlineData("""{"role":"user","content":[]}""", ".content")]
    [InlineData("""{"role":"user","content":5}""", ".content")]
    [InlineData("""{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image/png,abc"}}]}""", ".content[0].image_url.url")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.pdf"}}]}""", ".content[0].file.file_data")]
    [InlineData("""{"role":"user","content":[{"type":"file","file":{"filename":"a.pdf","file_data":"data:application/pdf,x"}}]}""", ".content[0].file.file_data")]
    [InlineData("""{"role":"user","content":[{"type":"input_audio","input_audio":{"data":"x"}}]}""", ".content[0].input_audio.format")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c"}]}""", ".tool_calls[0].function")]
    [InlineData("""{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"f","arguments":"[1,2]"}}]}""", ".tool_calls[0].function.arguments")]
    public void Message_of_the_wrong_shape_is_refused_with_its_path(string message, string path) =>
        Refused(Ending(message), "invalid_request", "messages[1]" + path).IsInvalid.ShouldBeTrue();

    [Theory]
    [InlineData("messages", "null", "messages")]
    [InlineData("stop", "5", "stop")]
    [InlineData("tools", "{}", "tools")]
    [InlineData("tools", """[{"type":"function"}]""", "tools[0].function")]
    [InlineData("tool_choice", "\"sometimes\"", "tool_choice")]
    [InlineData("parallel_tool_calls", "\"false\"", "parallel_tool_calls")]
    [InlineData("reasoning_effort", "2", "reasoning_effort")]
    [InlineData("response_format", "{}", "response_format.type")]
    [InlineData("response_format", """{"type":"json_schema","json_schema":{"name":"x"}}""", "response_format.json_schema.schema")]
    public void Parameter_of_the_wrong_type_is_refused_with_its_path(string parameter, string value, string param) =>
        Refused(With(parameter, value), "invalid_request", param);

    private static RequestTranslationException Refused(JsonObject chat, string code, string param)
    {
        var refusal = Should.Throw<RequestTranslationException>(() => ConverseRequestTranslator.Translate(chat));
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

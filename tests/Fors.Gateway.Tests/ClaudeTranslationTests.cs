using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Gateway.Tests;

/// <summary>
/// Chat Completions to a Claude model and back, against the files in <c>Golden/claude</c>: one case per file, with what goes in and what
/// must come out. After a deliberate change, or for a new case with only the input, run the tests with <c>UPDATE_GOLDEN=1</c> and review the
/// difference. What is refused is below; the table of both is in docs/calling-the-gateway.md.
/// </summary>
public sealed class ClaudeTranslationTests
{
    private const long Created = 1700000000;
    private const string StreamDivider = "=== Chat Completions";

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static TheoryData<string> Requests => Cases("requests");
    public static TheoryData<string> Answers => Cases("answers");
    public static TheoryData<string> Errors => Cases("errors");
    public static TheoryData<string> Streams => Cases("streams");

    [Theory]
    [MemberData(nameof(Requests))]
    public Task Request(string name) => CheckAsync("requests", name, "messages", golden =>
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
    public Task Answer(string name) => CheckAsync("answers", name, "chatCompletions", golden => AnthropicTranslator.ToChatCompletion(golden["messages"]!.AsObject(), Created));

    [Theory]
    [MemberData(nameof(Errors))]
    public Task Error(string name) => CheckAsync("errors", name, "chatCompletions", golden =>
        JsonNode.Parse(AnthropicTranslator.ToOpenAIError(golden["messages"] is JsonValue text ? text.GetValue<string>() : golden["messages"]!.ToJsonString()))!);

    /// <summary>The events as the provider sends them, a divider, and the events the client gets.</summary>
    [Theory]
    [MemberData(nameof(Streams))]
    public async Task Stream(string name)
    {
        var path = PathOf("streams", name);
        var golden = (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        var provider = golden.Split(StreamDivider)[0];

        var usage = new UsageAccumulator();
        var translator = new AnthropicStreamTranslator(usage, includeUsage: true, Created);
        var client = new StringBuilder();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(provider));
        await foreach (var evt in SseReader.ReadAsync(stream, TestContext.Current.CancellationToken))
        {
            foreach (var chunk in translator.Translate(evt))
            {
                client.Append("data: ").Append(chunk.Data).Append("\n\n");
            }
        }

        var actual = $"{provider}{StreamDivider}\n\n{client.ToString().TrimEnd()}\n";
        await CheckAsync(path, golden, actual);
    }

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

    private static TheoryData<string> Cases(string kind) => [.. Directory.EnumerateFiles(Folder(kind)).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    private static async Task CheckAsync(string kind, string name, string output, Func<JsonObject, JsonNode> translate)
    {
        var path = PathOf(kind, name);
        var golden = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        var expected = golden.ToJsonString(Readable) + "\n";
        golden[output] = translate(golden);
        await CheckAsync(path, expected, golden.ToJsonString(Readable) + "\n");
    }

    private static async Task CheckAsync(string path, string expected, string actual)
    {
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, actual, TestContext.Current.CancellationToken);
            return;
        }

        actual.ShouldBe(expected);
    }

    private static string PathOf(string kind, string name) => Path.Combine(Folder(kind), name);

    private static string Folder(string kind, [CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "Golden", "claude", kind);
}

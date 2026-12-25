using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Gateway.Tests;

/// <summary>
/// Chat Completions to a Claude model and back, against the files in <c>Golden/claude</c> (<see cref="GoldenFiles"/>). What differs between the
/// models, what is left out and what is refused is below; the table is in docs/calling-the-gateway.md.
/// </summary>
public sealed class ClaudeTranslationTests
{
    private const long Created = 1700000000;

    /// <summary>Of no known version, which counts as the newest.</summary>
    private const string Newest = "claude-x";

    private const string Tools = """[{"type":"function","function":{"name":"vader"}}]""";
    private static readonly GoldenFiles Golden = new("claude");

    public static TheoryData<string> Requests => Golden.Cases("requests");
    public static TheoryData<string> Answers => Golden.Cases("answers");
    public static TheoryData<string> Errors => Golden.Cases("errors");
    public static TheoryData<string> Streams => Golden.Cases("streams");

    /// <summary>A file can name the <c>model</c>, which is the newest otherwise. <c>ignored</c> are the parameters that were left out.</summary>
    [Theory]
    [MemberData(nameof(Requests))]
    public Task Request(string name) => Golden.CheckAsync("requests", name, "messages", golden =>
    {
        var caching = golden["promptCaching"] is { } mode ? Enum.Parse<PromptCacheMode>(mode.GetValue<string>()) : PromptCacheMode.Off;
        var chat = golden["chatCompletions"]!.AsObject();
        var before = chat.ToJsonString();
        var ignored = new SortedSet<string>(StringComparer.Ordinal);
        var translated = AnthropicRequestTranslator.Translate(chat, golden["model"]?.GetValue<string>() ?? Newest, caching, ignored: ignored);
        chat.ToJsonString().ShouldBe(before, "the next target of the alias gets the same request");
        golden.Remove("ignored");
        if (ignored.Count > 0)
        {
            golden["ignored"] = new JsonArray([.. ignored.Select(parameter => JsonValue.Create(parameter))]);
        }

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

    /// <summary>What is sent beside the conversation to models of different generations, for the same parameters.</summary>
    [Theory]
    // Sampling can be set up to 4.6: a temperature of at most 1, and not together with top_p.
    [InlineData("claude-opus-5-6", """{"temperature":0.2,"top_p":0.9,"top_k":40}""", "{}", "temperature, top_k, top_p")]
    [InlineData("claude-haiku-5-5", """{"temperature":0}""", "{}", "temperature")]
    [InlineData("claude-opus-4-7", """{"temperature":0.2}""", "{}", "temperature")]
    [InlineData("claude-sonnet-4-6", """{"temperature":0.2,"top_p":0.9,"top_k":40}""", """{"temperature":0.2,"top_k":40}""", "top_p")]
    [InlineData("claude-haiku-4-5-20251001", """{"temperature":1,"top_p":0.9}""", """{"top_p":0.9}""", "")]
    [InlineData("claude-haiku-4-5-20251001", """{"temperature":0.2,"top_p":1}""", """{"temperature":0.2}""", "")]
    [InlineData("claude-opus-4-1", """{"temperature":1.7}""", """{"temperature":1}""", "")]
    // Without a word of Claude in the name, nothing is known about the model.
    [InlineData("our-deployment", """{"temperature":1.7,"top_p":0.9,"reasoning_effort":"max"}""", """{"temperature":1.7,"top_p":0.9,"output_config":{"effort":"max"}}""", "")]
    [InlineData("our-deployment", """{"reasoning_effort":"none"}""", """{"thinking":{"type":"disabled"}}""", "")]
    // The newest always think, so the least they can do is the lowest effort.
    [InlineData("claude-opus-5-6", """{"reasoning_effort":"none"}""", """{"output_config":{"effort":"low"}}""", "")]
    [InlineData("claude-fable-5", """{"reasoning_effort":"none"}""", """{"output_config":{"effort":"low"}}""", "")]
    [InlineData("claude-opus-5", """{"reasoning_effort":"none"}""", """{"thinking":{"type":"disabled"}}""", "")]
    [InlineData("claude-haiku-5-5", """{"reasoning_effort":"none"}""", """{"thinking":{"type":"disabled"}}""", "")]
    [InlineData("claude-haiku-4-5", """{"reasoning_effort":"none"}""", """{"thinking":{"type":"disabled"}}""", "")]
    // Efforts were added over time: the closest one below.
    [InlineData("claude-opus-4-8", """{"reasoning_effort":"xhigh"}""", """{"output_config":{"effort":"xhigh"}}""", "")]
    [InlineData("claude-sonnet-4-6", """{"reasoning_effort":"xhigh"}""", """{"output_config":{"effort":"high"}}""", "")]
    [InlineData("claude-sonnet-4-6", """{"reasoning_effort":"max"}""", """{"output_config":{"effort":"max"}}""", "")]
    [InlineData("claude-opus-4-5", """{"reasoning_effort":"max"}""", """{"output_config":{"effort":"high"}}""", "")]
    [InlineData("claude-opus-4-5", """{"reasoning_effort":"minimal"}""", """{"output_config":{"effort":"low"}}""", "")]
    [InlineData("claude-haiku-4-5", """{"reasoning_effort":"low"}""", "{}", "reasoning_effort")]
    [InlineData("claude-3-7-sonnet-20250219", """{"reasoning_effort":"high"}""", "{}", "reasoning_effort")]
    public void Each_model_is_sent_what_it_takes(string model, string parameters, string expected, string left)
    {
        var chat = With("model", "\"alias\"");
        foreach (var (name, value) in JsonNode.Parse(parameters)!.AsObject())
        {
            chat[name] = value?.DeepClone();
        }

        var ignored = new SortedSet<string>(StringComparer.Ordinal);
        var sent = AnthropicRequestTranslator.Translate(chat, "deployment", modelName: model, ignored: ignored);

        sent["model"]!.GetValue<string>().ShouldBe("deployment");
        foreach (var name in (string[])["model", "messages", "max_tokens"])
        {
            sent.Remove(name);
        }

        sent.ToJsonString().ShouldBe(expected);
        string.Join(", ", ignored).ShouldBe(left);
    }

    /// <summary>Models that refuse a forced tool are asked for it instead, last in the conversation.</summary>
    [Theory]
    [InlineData("claude-opus-5", "\"required\"", """{"type":"any"}""", null)]
    [InlineData("claude-fable-5", """{"type":"function","function":{"name":"vader"}}""", """{"type":"tool","name":"vader"}""", null)]
    [InlineData("claude-haiku-5-5", "\"required\"", """{"type":"any"}""", null)]
    [InlineData("our-deployment", "\"required\"", """{"type":"any"}""", null)]
    [InlineData("claude-fable-5-1", "\"required\"", """{"type":"auto"}""", "Use one of the tools in your response.")]
    [InlineData("claude-sonnet-5-5", """{"type":"function","function":{"name":"vader"}}""", """{"type":"auto"}""", "Use the vader tool in your response.")]
    [InlineData("claude-opus-5-6", "\"auto\"", """{"type":"auto"}""", null)]
    [InlineData("claude-opus-5-6", "\"none\"", """{"type":"none"}""", null)]
    public void A_model_that_cannot_be_forced_to_use_a_tool_is_asked_to(string model, string choice, string expected, string? asked)
    {
        var chat = With("tools", Tools);
        chat["tool_choice"] = JsonNode.Parse(choice);
        var ignored = new HashSet<string>(StringComparer.Ordinal);

        var sent = AnthropicRequestTranslator.Translate(chat, model, ignored: ignored);

        sent["tool_choice"]!.ToJsonString().ShouldBe(expected);
        sent["messages"]!.AsArray().ShouldHaveSingleItem()!["content"]!.AsArray().Select(block => block!["text"]!.GetValue<string>()).ShouldBe(asked is null ? ["Hej"] : ["Hej", asked]);
        ignored.ShouldBeEmpty();
    }

    /// <summary>The answer is of the same kind without them, so the request is not stopped. The client is told which they were.</summary>
    [Theory]
    [InlineData("frequency_penalty", "0.5")]
    [InlineData("presence_penalty", "-1")]
    [InlineData("logit_bias", """{"1734":-100}""")]
    [InlineData("logprobs", "true")]
    [InlineData("top_logprobs", "3")]
    [InlineData("audio", """{"voice":"alloy","format":"wav"}""")]
    [InlineData("verbosity", "\"low\"")]
    [InlineData("seed", "7")]
    [InlineData("service_tier", "\"flex\"")]
    [InlineData("chat_template_kwargs", """{"enable_thinking":false}""")]
    public void Parameter_without_a_counterpart_is_left_out_and_named(string parameter, string value)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        AnthropicRequestTranslator.Translate(With(parameter, value), Newest, ignored: ignored).ToJsonString()
            .ShouldBe(AnthropicRequestTranslator.Translate(With("model", "\"alias\""), Newest).ToJsonString());
        ignored.ShouldBe([parameter]);
    }

    /// <summary>Without these the client could not use the answer: another target may take them.</summary>
    [Theory]
    [InlineData("n", "2", "n")]
    [InlineData("n", "\"1\"", "n")]
    [InlineData("modalities", """["text","audio"]""", "modalities")]
    [InlineData("web_search_options", "{}", "web_search_options")]
    [InlineData("functions", """[{"name":"f"}]""", "functions")]
    [InlineData("function_call", "\"auto\"", "function_call")]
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
    [InlineData("tool_choice", """{"type":"function","function":{}}""", "tool_choice.function.name")]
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
    [InlineData("temperature", "1")]
    [InlineData("top_p", "1.0")]
    public void Default_value_changes_nothing(string parameter, string value)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        AnthropicRequestTranslator.Translate(With(parameter, value), Newest, ignored: ignored).ToJsonString()
            .ShouldBe(AnthropicRequestTranslator.Translate(With("model", "\"alias\""), Newest).ToJsonString());
        ignored.ShouldBeEmpty();
    }

    private static RequestTranslationException Refused(JsonObject chat, string code, string param)
    {
        var refusal = Should.Throw<RequestTranslationException>(() => AnthropicRequestTranslator.Translate(chat, Newest));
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

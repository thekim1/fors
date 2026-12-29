using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>What is sent to Google's two platforms for each kind of model, and what the client gets of the answer.</summary>
public sealed class GoogleAdapterTests
{
    private const string GeminiApi = "https://generativelanguage.googleapis.com/v1beta/openai/";
    private const string Vertex = "https://aiplatform.eu.rep.googleapis.com/v1/projects/my-project/locations/eu";
    private const string Completion = """{"id":"1","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"Hej"},"finish_reason":"stop"}],"usage":{"prompt_tokens":4,"completion_tokens":2,"total_tokens":6}}""";
    private const string Message = """{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"text","text":"Hej"}],"stop_reason":"end_turn","usage":{"input_tokens":9,"output_tokens":2}}""";

    private static readonly string ServiceAccount = TestGoogleKey.Create();

    private static FakeProvider OnVertex(Func<FakeProvider.Sent, HttpResponseMessage>? answer = null) => new() { AuthMode = ProviderAuthMode.GoogleServiceAccount, Credential = ServiceAccount, Answer = answer };

    [Fact]
    public async Task The_Gemini_API_is_called_at_its_OpenAI_compatible_endpoint()
    {
        using var provider = new FakeProvider().Answers(Completion);
        var result = await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions,
            """{"model":"alias","messages":[{"role":"user","content":"Hej då"}],"temperature":0.2,"user":"u","store":true,"seed":7,"frequency_penalty":0}""");

        provider.Request.Address.AbsoluteUri.ShouldBe("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions");
        provider.Request.Headers["Authorization"].ShouldBe("Bearer test-key");
        provider.Request.Text.ShouldBe("""{"model":"gemini-4-flash","messages":[{"role":"user","content":"Hej då"}],"temperature":0.2,"user":"u"}""");
        var answer = result.ShouldBeOfType<ProviderJsonResult>();
        Encoding.UTF8.GetString(answer.Body.Span).ShouldBe(Completion);
        answer.Usage.ShouldBe(new TokenUsage(4, 0, 2));
    }

    [Fact]
    public async Task Vertex_AI_gets_the_publisher_with_the_model_and_a_token_for_the_service_account()
    {
        using var provider = OnVertex().Answers(Completion);
        await provider.SendAsync(ProviderType.VertexAI, Vertex, "gemini-4-flash", GatewayEndpoint.ChatCompletions,
            """{"model":"alias","messages":[{"role":"user","content":"Hej"}],"user":"u","service_tier":"auto","seed":7,"web_search_options":{"search_context_size":"medium"}}""");

        provider.Request.Address.AbsoluteUri.ShouldBe(Vertex + "/endpoints/openapi/chat/completions");
        provider.Request.Headers["Authorization"].ShouldBe("Bearer google-token");
        provider.Request.Text.ShouldBe("""{"model":"google/gemini-4-flash","web_search_options":{},"messages":[{"role":"user","content":"Hej"}],"seed":7}""");
    }

    [Fact]
    public async Task Another_publishers_model_on_Vertex_AI_gets_the_request_as_it_is()
    {
        using var provider = OnVertex().Answers(Completion);
        await provider.SendAsync(ProviderType.VertexAI, Vertex, "openai/gpt-oss-120b-maas", GatewayEndpoint.ChatCompletions, """{"model":"alias","messages":[],"top_k":3,"logit_bias":{"1":2}}""");
        provider.Request.Path.ShouldEndWith("/endpoints/openapi/chat/completions");
        provider.Request.Text.ShouldBe("""{"model":"openai/gpt-oss-120b-maas","messages":[],"top_k":3,"logit_bias":{"1":2}}""");
    }

    [Theory]
    [InlineData("claude-sonnet-5-5")]
    [InlineData("anthropic/claude-sonnet-5-5")]
    public async Task Claude_on_Vertex_AI_gets_the_clients_own_request(string model)
    {
        using var provider = OnVertex().Answers(Message);
        var result = await provider.SendAsync(ProviderType.VertexAI, Vertex, model, GatewayEndpoint.AnthropicMessages, """{"model":"alias","max_tokens":5,"messages":[{"role":"user","content":"Hej"}]}""");
        provider.Request.Address.AbsoluteUri.ShouldBe(Vertex + "/publishers/anthropic/models/claude-sonnet-5-5:rawPredict");
        provider.Request.Text.ShouldBe("""{"anthropic_version":"vertex-2023-10-16","max_tokens":5,"messages":[{"role":"user","content":"Hej"}]}""");
        Encoding.UTF8.GetString(result.ShouldBeOfType<ProviderJsonResult>().Body.Span).ShouldBe(Message);
    }

    [Fact]
    public async Task Claude_on_Vertex_AI_streams_and_answers_chat_completions()
    {
        const string events = """
            event: message_start
            data: {"type":"message_start","message":{"id":"m","model":"claude","usage":{"input_tokens":9,"output_tokens":1}}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hej"}}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":4}}

            event: message_stop
            data: {"type":"message_stop"}


            """;
        using var provider = OnVertex().Answers(events, contentType: "text/event-stream");
        var result = await provider.SendAsync(ProviderType.VertexAI, Vertex, "claude-haiku-4-5@20251001", GatewayEndpoint.ChatCompletions, """{"model":"alias","stream":true,"messages":[{"role":"user","content":"Hej"}]}""");
        var chunks = await result.EventsAsync();

        provider.Request.Path.ShouldEndWith("/publishers/anthropic/models/claude-haiku-4-5@20251001:streamRawPredict");
        provider.Request.Json["stream"]!.GetValue<bool>().ShouldBeTrue(); // here the body has to say it too
        chunks[^1].IsDone.ShouldBeTrue();
        chunks.ShouldContain(c => c.Data.Contains("\"content\":\"Hej\"", StringComparison.Ordinal));
        result.ShouldBeOfType<ProviderStreamResult>().Usage.ToTokenUsage(0).ShouldBe(new TokenUsage(9, 0, 4));
    }

    [Fact]
    public async Task Tokens_for_Claude_on_Vertex_AI_are_counted_at_an_address_of_its_own()
    {
        using var provider = OnVertex().Answers("""{"input_tokens":17}""");
        var result = await provider.SendAsync(ProviderType.VertexAI, Vertex, "claude-sonnet-5-5", GatewayEndpoint.AnthropicCountTokens, """{"model":"alias","messages":[]}""");
        provider.Request.Path.ShouldEndWith("/publishers/anthropic/models/count-tokens:rawPredict");
        provider.Request.Text.ShouldBe("""{"anthropic_version":"vertex-2023-10-16","model":"claude-sonnet-5-5","messages":[]}""");
        result.Json().ToJsonString().ShouldBe("""{"input_tokens":17}""");
    }

    [Theory]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.Responses)]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.AnthropicMessages)]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ImageEdits)]
    [InlineData(ProviderType.VertexAI, Vertex, "gemini-4-flash", GatewayEndpoint.Responses)]
    [InlineData(ProviderType.VertexAI, Vertex, "gemini-4-flash", GatewayEndpoint.AnthropicMessages)]
    [InlineData(ProviderType.VertexAI, Vertex, "claude-sonnet-5-5", GatewayEndpoint.Embeddings)]
    public async Task What_a_model_does_not_serve_is_not_sent(ProviderType type, string address, string model, GatewayEndpoint endpoint)
    {
        using var provider = new FakeProvider();
        (await provider.SendAsync(type, address, model, endpoint, """{"model":"alias","messages":[]}""")).Failure().Reason.ShouldBe(ProviderFailure.EndpointNotSupported.Reason);
        provider.Requests.ShouldBeEmpty();
    }

    /// <summary>
    /// The Gemini API answers these with "Unknown name", whichever model it is, and Vertex AI ignores them without a word. The answer is of the same
    /// kind without them, so the request is not stopped. The client is told which they were.
    /// </summary>
    [Theory]
    [InlineData(ProviderType.Gemini, "frequency_penalty", "0.5")]
    [InlineData(ProviderType.Gemini, "logprobs", "true")]
    [InlineData(ProviderType.Gemini, "top_logprobs", "3")]
    [InlineData(ProviderType.Gemini, "logit_bias", """{"1734":-100}""")]
    [InlineData(ProviderType.Gemini, "verbosity", "\"low\"")]
    [InlineData(ProviderType.Gemini, "top_k", "3")]
    [InlineData(ProviderType.Gemini, "seed", "7")]
    [InlineData(ProviderType.Gemini, "metadata", """{"a":"b"}""")]
    [InlineData(ProviderType.Gemini, "moderation", """{"model":"m"}""")]
    [InlineData(ProviderType.Gemini, "prompt_cache_options", """{"a":"b"}""")]
    [InlineData(ProviderType.Gemini, "chat_template_kwargs", """{"enable_thinking":false}""")]
    [InlineData(ProviderType.Gemini, "min_p", "0.1")]
    [InlineData(ProviderType.Gemini, "repetition_penalty", "1.1")]
    [InlineData(ProviderType.Gemini, "thinking", """{"type":"adaptive"}""")]
    [InlineData(ProviderType.Gemini, "output_config", """{"effort":"low"}""")]
    [InlineData(ProviderType.Gemini, "reasoning", """{"effort":"low"}""")]
    [InlineData(ProviderType.Gemini, "stop_sequences", """["X"]""")]
    [InlineData(ProviderType.Gemini, "text", """{"verbosity":"low"}""")]
    [InlineData(ProviderType.VertexAI, "logprobs", "true")]
    [InlineData(ProviderType.VertexAI, "top_logprobs", "3")]
    [InlineData(ProviderType.VertexAI, "logit_bias", """{"1734":-100}""")]
    [InlineData(ProviderType.VertexAI, "verbosity", "\"low\"")]
    [InlineData(ProviderType.VertexAI, "top_k", "3")]
    [InlineData(ProviderType.VertexAI, "user", "\"u\"")]
    [InlineData(ProviderType.VertexAI, "service_tier", "\"flex\"")]
    [InlineData(ProviderType.VertexAI, "metadata", """{"a":"b"}""")]
    [InlineData(ProviderType.VertexAI, "something_new", "1")]
    public async Task What_the_endpoint_does_not_know_is_left_out_and_named(ProviderType type, string parameter, string value)
    {
        using var provider = await SentAsync(type, parameter, value);
        provider.Ignored.ShouldBe([parameter]);
    }

    /// <summary>Without these the client could not use the answer: another target may take them.</summary>
    [Theory]
    [InlineData("web_search_options", "{}")]
    [InlineData("functions", """[{"name":"f"}]""")]
    [InlineData("function_call", "\"auto\"")]
    [InlineData("tools", """[{"type":"custom","custom":{"name":"sql"}}]""", "tools[0].type")]
    [InlineData("tool_choice", """{"type":"allowed_tools","allowed_tools":{"mode":"auto","tools":[]}}""")]
    public Task The_Gemini_API_is_not_sent_what_it_would_refuse(string parameter, string value, string? param = null) =>
        RefusedAsync(ProviderType.Gemini, GeminiApi, parameter, value, param ?? parameter);

    /// <summary>Vertex AI ignores what it does not know: the client would never learn that its setting had no effect.</summary>
    [Theory]
    [InlineData("web_search_options", """{"user_location":{"type":"approximate"}}""", "web_search_options.user_location")]
    [InlineData("tools", """[{"type":"custom","custom":{"name":"sql"}}]""", "tools[0].type")]
    [InlineData("tool_choice", """{"type":"allowed_tools","allowed_tools":{"mode":"auto","tools":[]}}""")]
    public Task Vertex_AI_is_not_sent_what_it_would_ignore(string parameter, string value, string? param = null) =>
        RefusedAsync(ProviderType.VertexAI, Vertex, parameter, value, param ?? parameter);

    [Fact]
    public Task Vertex_AI_cannot_be_told_to_call_one_tool_at_a_time()
    {
        var chat = With("tools", """[{"type":"function","function":{"name":"f"}}]""");
        chat["parallel_tool_calls"] = false;
        return RefusedAsync(ProviderType.VertexAI, Vertex, chat, "parallel_tool_calls");
    }

    /// <summary>Google reads both spellings; the gateway's limit on output tokens, say, would only see one of them.</summary>
    [Theory]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, "maxTokens")]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, "streamOptions")]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, "extraBody")]
    [InlineData(ProviderType.Gemini, GeminiApi, "gemini-4-flash-image", GatewayEndpoint.ImageGenerations, "generationConfig")]
    [InlineData(ProviderType.VertexAI, Vertex, "gemini-4-flash", GatewayEndpoint.ChatCompletions, "maxTokens")]
    [InlineData(ProviderType.VertexAI, Vertex, "openai/gpt-oss-120b-maas", GatewayEndpoint.ChatCompletions, "maxTokens")]
    public async Task Another_spelling_of_a_parameter_is_refused(ProviderType type, string address, string model, GatewayEndpoint endpoint, string name)
    {
        using var provider = new FakeProvider();
        var failure = (await provider.SendAsync(type, address, model, endpoint, new JsonObject { ["model"] = "alias", ["messages"] = new JsonArray(), [name] = 5 })).Failure();
        failure.StatusCode.ShouldBe(400);
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(name);
        provider.Requests.ShouldBeEmpty();
    }

    /// <summary>
    /// What a key may attach goes by the type of a part, and what a tool may do by the tool's type. Google documents a file in a part of the type
    /// <c>image_url</c> only, but nothing says that it leaves one alone that stands beside a text.
    /// </summary>
    [Theory]
    [InlineData("messages", """[{"role":"user","content":[{"type":"text","text":"Hej","image_url":{"url":"data:application/pdf;base64,JVBERi0="}}]}]""", "messages[0].content[0].image_url")]
    [InlineData("messages", """[{"role":"user","content":[{"type":"text","text":"Hej"},{"input_audio":{"data":"AAAA","format":"wav"}}]}]""", "messages[0].content[1].input_audio")]
    [InlineData("messages", """[{"role":"user","content":[{"type":"text","text":"Hej","imageUrl":{"url":"data:application/pdf;base64,JVBERi0="}}]}]""", "messages[0].content[0].imageUrl")]
    [InlineData("messages", """[{"role":"tool","tool_call_id":"c","content":"{}","extraContent":{"google":{"parts":[{"inlineData":{"mimeType":"application/pdf","data":"JVBERi0="}}]}}}]""", "messages[0].extraContent")]
    [InlineData("tools", """[{"type":"function","function":{"name":"f"},"googleSearch":{}}]""", "tools[0].googleSearch")]
    public async Task A_file_or_a_tool_cannot_hide_behind_another_type(string parameter, string value, string param)
    {
        foreach (var (type, address, model) in new[]
        {
            (ProviderType.Gemini, GeminiApi, "gemini-4-flash"), (ProviderType.VertexAI, Vertex, "gemini-4-flash"), (ProviderType.VertexAI, Vertex, "openai/gpt-oss-120b-maas"),
        })
        {
            if (parameter == "tools" && model.StartsWith("openai/", StringComparison.Ordinal))
            {
                continue; // an open model has its server's own parameters
            }

            using var provider = new FakeProvider();
            var failure = (await provider.SendAsync(type, address, model, GatewayEndpoint.ChatCompletions, With(parameter, value))).Failure();
            failure.StatusCode.ShouldBe(400);
            JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
            provider.Requests.ShouldBeEmpty();
        }
    }

    /// <summary>What an SDK writes out although the caller did not set it.</summary>
    [Theory]
    [InlineData("logprobs", "false")]
    [InlineData("top_logprobs", "0")]
    [InlineData("logit_bias", "{}")]
    [InlineData("verbosity", "\"medium\"")]
    [InlineData("top_k", "null")]
    public async Task What_changes_nothing_is_left_out(string parameter, string value)
    {
        foreach (var type in new[] { ProviderType.Gemini, ProviderType.VertexAI })
        {
            using var provider = await SentAsync(type, parameter, value);
            provider.Ignored.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task Only_the_usage_is_asked_for_in_a_stream()
    {
        using var provider = new FakeProvider().Answers("data: [DONE]\n\n", contentType: "text/event-stream");
        var body = JsonNode.Parse("""{"model":"alias","stream":true,"stream_options":{"include_usage":false,"include_obfuscation":false},"messages":[]}""")!.AsObject();
        await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, body);
        provider.Request.Json["stream_options"]!.ToJsonString().ShouldBe("""{"include_usage":true}""");
    }

    [Theory]
    [InlineData("""{"filename":"beslut.pdf","file_data":"data:application/pdf;base64,JVBERi0="}""", "data:application/pdf;base64,JVBERi0=")]
    [InlineData("""{"filename":"beslut.PDF","file_data":"JVBERi0="}""", "data:application/pdf;base64,JVBERi0=")]
    [InlineData("""{"filename":"lista.csv","file_data":"YTtiCg=="}""", "data:text/plain;base64,YTtiCg==")]
    public async Task A_file_is_sent_as_Google_takes_it_and_the_clients_request_is_left_as_it_was(string file, string url)
    {
        using var provider = OnVertex().Answers(Completion);
        var body = JsonNode.Parse($$$"""{"model":"alias","messages":[{"role":"user","content":[{"type":"text","text":"Läs"},{"type":"file","file":{{{file}}}}]}]}""")!.AsObject();
        var messages = body["messages"]!.ToJsonString();
        await provider.SendAsync(ProviderType.VertexAI, Vertex, "gemini-4-flash", GatewayEndpoint.ChatCompletions, body);
        provider.Request.Json["messages"]![0]!["content"]![1]!.ToJsonString().ShouldBe($$$"""{"type":"image_url","image_url":{"url":"{{{url}}}"}}""");
        body["messages"]!.ToJsonString().ShouldBe(messages);
    }

    [Theory]
    [InlineData("""{"file_id":"file-abc"}""", "messages[0].content[0].file.file_id")]
    [InlineData("""{"filename":"a.pdf"}""", "messages[0].content[0].file.file_data")]
    [InlineData("""{"filename":"a.docx","file_data":"UEs="}""", "messages[0].content[0].file.file_data")]
    public async Task A_file_Google_cannot_take_is_refused_by_name(string file, string param)
    {
        using var provider = new FakeProvider();
        var body = JsonNode.Parse($$$"""{"model":"alias","messages":[{"role":"user","content":[{"type":"file","file":{{{file}}}}]}]}""")!.AsObject();
        var before = body["messages"]!.ToJsonString();
        var failure = (await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, body)).Failure();
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
        body["messages"]!.ToJsonString().ShouldBe(before);
    }

    [Fact]
    public async Task A_tool_call_without_the_signature_Gemini_wants_gets_the_documented_stand_in()
    {
        const string conversation = """
            [{"role":"user","content":"Förra frågan"},
             {"role":"assistant","tool_calls":[{"id":"a","type":"function","function":{"name":"f","arguments":"{}"}}]},{"role":"tool","tool_call_id":"a","content":"1"},
             {"role":"user","content":"Hej"},
             {"role":"assistant","tool_calls":[{"id":"b","type":"function","function":{"name":"f","arguments":"{}"},"extra_content":{"google":{"thought_signature":"from-the-model"}}}]},{"role":"tool","tool_call_id":"b","content":"2"},
             {"role":"assistant","tool_calls":[{"id":"c","type":"function","function":{"name":"f","arguments":"{}"}},{"id":"d","type":"function","function":{"name":"f","arguments":"{}"}}]},{"role":"tool","tool_call_id":"c","content":"3"}]
            """;
        var body = new JsonObject { ["model"] = "alias", ["messages"] = JsonNode.Parse(conversation) };
        var before = body["messages"]!.ToJsonString();

        using var provider = new FakeProvider().Answers(Completion);
        await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, body);
        var sent = provider.Request.Json["messages"]!.AsArray();
        Signature(sent[1]!, 0).ShouldBeNull(); // an earlier turn needs none
        Signature(sent[4]!, 0).ShouldBe("from-the-model");
        Signature(sent[6]!, 0).ShouldBe("skip_thought_signature_validator");
        Signature(sent[6]!, 1).ShouldBeNull(); // only the first call of a step has one
        body["messages"]!.ToJsonString().ShouldBe(before);

        using var older = new FakeProvider().Answers(Completion);
        await older.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-2.5-flash", GatewayEndpoint.ChatCompletions, body);
        older.Request.Json["messages"]!.ToJsonString().ShouldBe(before); // it does not ask for any

        static string? Signature(JsonNode message, int call) => message["tool_calls"]![call]!["extra_content"]?["google"]?["thought_signature"]?.GetValue<string>();
    }

    /// <summary>A conversation can go on with another provider's model, which may refuse the field Google keeps its signature in.</summary>
    [Fact]
    public async Task A_provider_that_refuses_Googles_signatures_gets_the_request_without_them()
    {
        var body = JsonNode.Parse("""
            {"model":"alias","messages":[{"role":"user","content":"Hej"},{"role":"assistant","tool_calls":[{"id":"b","type":"function","function":{"name":"f","arguments":"{}"},"extra_content":{"google":{"thought_signature":"s"}}}]}]}
            """)!.AsObject();
        var before = body["messages"]!.ToJsonString();
        const string refusal = """{"error":{"message":"Unknown parameter: 'messages[1].tool_calls[0].extra_content'.","type":"invalid_request_error","param":"messages[1].tool_calls[0].extra_content","code":"unknown_parameter"}}""";
        using var provider = new FakeProvider().Answers(refusal, HttpStatusCode.BadRequest).Answers(Completion);
        (await provider.SendAsync(ProviderType.OpenAI, "https://api.openai.com/v1", "gpt-5.5", GatewayEndpoint.ChatCompletions, body)).ShouldBeOfType<ProviderJsonResult>();
        provider.Requests.Count.ShouldBe(2);
        provider.Requests[0].Text.ShouldContain("extra_content");
        provider.Requests[1].Text.ShouldNotContain("extra_content");
        body["messages"]!.ToJsonString().ShouldBe(before);

        // Refused for good, or for something the client wrote: sent once more at most.
        using var stubborn = new FakeProvider().Answers(refusal, HttpStatusCode.BadRequest);
        (await stubborn.SendAsync(ProviderType.OpenAI, "https://api.openai.com/v1", "gpt-5.5", GatewayEndpoint.ChatCompletions, body)).Failure().StatusCode.ShouldBe(400);
        stubborn.Requests.Count.ShouldBe(2);
        using var other = new FakeProvider().Answers(refusal, HttpStatusCode.BadRequest);
        (await other.SendAsync(ProviderType.OpenAI, "https://api.openai.com/v1", "gpt-5.5", GatewayEndpoint.ChatCompletions, """{"model":"alias","messages":[{"role":"user","content":"extra_content"}]}""")).Failure().StatusCode.ShouldBe(400);
        other.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_error_in_the_middle_of_a_stream_reaches_the_client_as_OpenAI_sends_one()
    {
        const string events = """
            data: {"id":"1","object":"chat.completion.chunk","choices":[{"index":0,"delta":{"content":"Hej"}}]}

            data: [{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}]


            """;
        using var provider = new FakeProvider().Answers(events, contentType: "text/event-stream");
        var result = await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, """{"model":"alias","stream":true,"messages":[]}""");
        (await result.EventsAsync())[1].Data.ShouldBe("""{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}""");

        using var first = new FakeProvider().Answers("""data: [{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}]""" + "\n\n", contentType: "text/event-stream");
        (await first.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash", GatewayEndpoint.ChatCompletions, """{"model":"alias","stream":true,"messages":[]}""")).Failure().StatusCode.ShouldBe(503);
    }

    [Fact]
    public async Task The_Gemini_API_embeds_and_draws_without_the_fields_it_refuses()
    {
        using var embeddings = new FakeProvider().Answers("""{"embeddings":[{"values":[0.5]}],"usageMetadata":{"promptTokenCount":3}}""");
        var result = await embeddings.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Hej"],"user":"u","dimensions":256,"encoding_format":"base64"}""", ModelKind.Embedding);
        embeddings.Request.Text.ShouldBe("""{"requests":[{"model":"models/gemini-embedding-2","content":{"parts":[{"text":"Hej"}]},"outputDimensionality":256}]}""");
        result.Json()["data"]![0]!["embedding"]!.GetValue<string>().ShouldBe("AAAAPw==");

        using var images = new FakeProvider().Answers("""{"created":1,"data":[{"b64_json":"YWJj"}]}""");
        await images.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash-image", GatewayEndpoint.ImageGenerations, """{"model":"alias","prompt":"En fors","n":1,"size":"1024x1024","background":"auto","output_format":"png","moderation":"auto"}""", ModelKind.Image);
        images.Request.Path.ShouldBe("/v1beta/openai/images/generations");
        images.Request.Text.ShouldBe("""{"model":"gemini-4-flash-image","prompt":"En fors","n":1,"size":"1024x1024"}""");
    }

    /// <summary>Google refuses a whole request for a name it does not know. The client cannot help what an administrator's request policy added.</summary>
    [Fact]
    public async Task The_Gemini_API_embeds_and_draws_without_what_a_policy_added_and_it_does_not_know()
    {
        using var embeddings = new FakeProvider { PolicyParameters = new HashSet<string> { "truncation", "dimensions", "user" } }
            .Answers("""{"embeddings":[{"values":[0.5]}],"usageMetadata":{"promptTokenCount":3}}""");
        await embeddings.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Hej"],"truncation":true,"dimensions":256,"user":"u"}""", ModelKind.Embedding);
        embeddings.Request.Text.ShouldBe("""{"requests":[{"model":"models/gemini-embedding-2","content":{"parts":[{"text":"Hej"}]},"outputDimensionality":256}]}""");
        embeddings.Ignored.ShouldBe(["truncation"]);

        using var images = new FakeProvider { PolicyParameters = new HashSet<string> { "background", "moderation", "output_format", "quality", "safety_identifier" } }
            .Answers("""{"created":1,"data":[{"b64_json":"YWJj"}]}""");
        await images.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4-flash-image", GatewayEndpoint.ImageGenerations,
            """{"model":"alias","prompt":"En fors","background":"transparent","moderation":"auto","output_format":"webp","quality":"low","safety_identifier":"s"}""", ModelKind.Image);
        images.Request.Text.ShouldBe("""{"model":"gemini-4-flash-image","prompt":"En fors","quality":"low"}""");
        images.Ignored.ShouldBe(["background", "output_format", "safety_identifier"]); // moderation has the value it has when it is left out
    }

    [Fact]
    public async Task More_texts_than_OpenAI_allows_are_refused_before_a_call_is_made()
    {
        using var provider = new FakeProvider();
        var body = new JsonObject { ["model"] = "alias", ["input"] = new JsonArray([.. Enumerable.Repeat("a", 2049).Select(t => JsonValue.Create(t))]) };

        var failure = (await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, body.ToJsonString(), ModelKind.Embedding)).Failure();

        failure.StatusCode.ShouldBe(400);
        failure.Body!.ShouldContain("at most 2048 texts");
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_text_as_many_tokens_is_not_counted_as_many_texts()
    {
        using var provider = new FakeProvider();
        var body = new JsonObject { ["model"] = "alias", ["input"] = new JsonArray([.. Enumerable.Range(1, 3000).Select(t => JsonValue.Create(t))]) };

        var failure = (await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, body.ToJsonString(), ModelKind.Embedding)).Failure();

        failure.StatusCode.ShouldBe(400);
        failure.Body!.ShouldContain("texts, not tokens");
    }

    [Theory]
    [InlineData(GatewayEndpoint.ImageGenerations, """{"model":"alias","prompt":"En fors","background":"transparent"}""", "background")]
    [InlineData(GatewayEndpoint.ImageGenerations, """{"model":"alias","prompt":"En fors","output_format":"webp"}""", "output_format")]
    [InlineData(GatewayEndpoint.Embeddings, """{"model":"alias","input":"Hej","input_type":"search_query"}""", "input_type")]
    [InlineData(GatewayEndpoint.Embeddings, """{"model":"alias","input":"Hej","encodingFormat":"base64"}""", "encodingFormat")]
    public async Task The_Gemini_API_is_not_asked_for_what_it_cannot_do(GatewayEndpoint endpoint, string body, string param)
    {
        using var provider = new FakeProvider();
        var failure = (await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-4", endpoint, body)).Failure();
        failure.StatusCode.ShouldBe(400);
        failure.AnotherMayAccept.ShouldBeTrue();
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
    }

    /// <summary>The answer is Google's, with fewer numbers. The key goes in Google's header: these addresses refuse it as a Bearer token.</summary>
    [Fact]
    public async Task The_Gemini_API_embeds_in_its_own_format_which_says_what_it_cost()
    {
        using var provider = new FakeProvider().Answers("""{"embeddings":[{"values":[-0.08224059,0.03838891]},{"values":[-0.06578441,0.0077211866]}],"usageMetadata":{"promptTokenCount":4,"promptTokenDetails":[{"modality":"TEXT","tokenCount":4}]}}""");
        var result = await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Hello world","Hej världen"]}""", ModelKind.Embedding);

        provider.Request.Address.AbsoluteUri.ShouldBe("https://generativelanguage.googleapis.com/v1beta/models/gemini-embedding-2:batchEmbedContents");
        provider.Request.Headers["x-goog-api-key"].ShouldBe("test-key");
        provider.Request.Headers.ShouldNotContainKey("Authorization");
        result.Json()["data"]!.AsArray().Select(d => d!["index"]!.GetValue<int>()).ShouldBe([0, 1]);
        result.Json()["data"]!.AsArray().Select(d => d!["embedding"]![0]!.GetValue<double>()).ShouldBe([-0.08224059, -0.06578441]);
        result.Json()["usage"]!.ToJsonString().ShouldBe("""{"prompt_tokens":4,"total_tokens":4}""");
        result.ShouldBeOfType<ProviderJsonResult>().Usage.ShouldBe(new TokenUsage(4, 0, 0));
    }

    [Fact]
    public async Task The_Gemini_API_gets_a_hundred_texts_in_a_call()
    {
        using var provider = new FakeProvider
        {
            Answer = request => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new JsonObject
                {
                    ["embeddings"] = new JsonArray([.. request.Json["requests"]!.AsArray().Select(r =>
                        new JsonObject { ["values"] = new JsonArray(int.Parse(r!["content"]!["parts"]![0]!["text"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture)) })]),
                    ["usageMetadata"] = new JsonObject { ["promptTokenCount"] = request.Json["requests"]!.AsArray().Count },
                }.ToJsonString()),
            },
        };
        var numbers = Enumerable.Range(0, 250).ToArray();
        var body = new JsonObject { ["model"] = "alias", ["input"] = new JsonArray([.. numbers.Select(n => JsonValue.Create($"{n}"))]) };
        var result = await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, body.ToJsonString(), ModelKind.Embedding);

        provider.Requests.Select(r => r.Json["requests"]!.AsArray().Count).Order().ShouldBe([50, 100, 100]);
        result.Json()["data"]!.AsArray().Select(d => d!["embedding"]![0]!.GetValue<int>()).ShouldBe(numbers);
        result.ShouldBeOfType<ProviderJsonResult>().Usage.InputTokens.ShouldBe(250);
    }

    [Fact]
    public async Task Gemini_embeddings_without_a_token_count_are_estimated_from_the_texts()
    {
        using var provider = new FakeProvider().Answers("""{"embeddings":[{"values":[0.5]},{"values":[0.25]}]}""");
        var result = await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-001", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Tolv tecken.","Åtta tkn"]}""", ModelKind.Embedding);
        result.ShouldBeOfType<ProviderJsonResult>().Usage.InputTokens.ShouldBe(5);
    }

    [Fact]
    public async Task Fewer_vectors_than_texts_from_the_Gemini_API_are_a_failure()
    {
        using var provider = new FakeProvider().Answers("""{"embeddings":[{"values":[0.5]}],"usageMetadata":{"promptTokenCount":4}}""");
        (await provider.SendAsync(ProviderType.Gemini, GeminiApi, "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Ett","Två"]}""", ModelKind.Embedding))
            .Failure().ShouldBe(ProviderFailure.InvalidJson);
    }

    [Fact]
    public async Task A_proxy_with_paths_of_its_own_gets_Gemini_embeddings_in_OpenAIs_format()
    {
        using var provider = new FakeProvider().Answers("""{"object":"list","data":[{"object":"embedding","embedding":[0.5]}],"model":"gemini-embedding-2"}""");
        await provider.SendAsync(ProviderType.Gemini, "https://proxy.example.se/gemini", "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":"Hej","user":"u"}""", ModelKind.Embedding);
        provider.Request.Path.ShouldBe("/gemini/embeddings");
        provider.Request.Headers["Authorization"].ShouldBe("Bearer test-key");
        provider.Request.Text.ShouldBe("""{"model":"gemini-embedding-2","input":"Hej"}""");
    }

    [Fact]
    public async Task Vertex_AI_embeds_several_texts_in_a_call()
    {
        using var provider = OnVertex().Answers("""{"predictions":[{"embeddings":{"values":[0.5],"statistics":{"token_count":3.0,"truncated":false}}},{"embeddings":{"values":[0.25],"statistics":{"token_count":4}}}],"metadata":{"billableCharacterCount":6}}""");
        var result = await provider.SendAsync(ProviderType.VertexAI, Vertex, "text-multilingual-embedding-002", GatewayEndpoint.Embeddings,
            """{"model":"alias","input":["Ett","Två"],"dimensions":256,"input_type":"search_query"}""", ModelKind.Embedding);
        provider.Request.Path.ShouldEndWith("/publishers/google/models/text-multilingual-embedding-002:predict");
        provider.Request.Text.ShouldBe("""{"instances":[{"content":"Ett","task_type":"RETRIEVAL_QUERY"},{"content":"Två","task_type":"RETRIEVAL_QUERY"}],"parameters":{"autoTruncate":false,"outputDimensionality":256}}""");
        result.Json()["data"]!.AsArray().Select(d => d!["embedding"]![0]!.GetValue<double>()).ShouldBe([0.5, 0.25]);
        result.ShouldBeOfType<ProviderJsonResult>().Usage.ShouldBe(new TokenUsage(7, 0, 0));
    }

    [Fact]
    public async Task Vertex_AI_gets_as_many_texts_as_it_takes_and_newer_models_one()
    {
        using var many = OnVertex(Predictions);
        await many.SendAsync(ProviderType.VertexAI, Vertex, "text-embedding-005", GatewayEndpoint.Embeddings, Texts(300, 10), ModelKind.Embedding);
        many.Requests.Select(r => r.Json["instances"]!.AsArray().Count).Order().ShouldBe([50, 250]);

        using var longer = OnVertex(Predictions);
        await longer.SendAsync(ProviderType.VertexAI, Vertex, "text-embedding-005", GatewayEndpoint.Embeddings, Texts(5, 9_000), ModelKind.Embedding);
        longer.Requests.Select(r => r.Json["instances"]!.AsArray().Count).Order().ShouldBe([1, 2, 2]);

        using var one = OnVertex(Predictions);
        await one.SendAsync(ProviderType.VertexAI, Vertex, "gemini-embedding-001", GatewayEndpoint.Embeddings, Texts(3, 10), ModelKind.Embedding);
        one.Requests.Select(r => r.Json["instances"]!.AsArray().Count).ShouldBe([1, 1, 1]);
        one.TokenRequests.Count.ShouldBe(1); // one token for all of them

        using var newest = OnVertex().Answers("""{"embedding":{"values":[0.5]},"usageMetadata":{"promptTokenCount":3}}""");
        var result = await newest.SendAsync(ProviderType.VertexAI, Vertex, "gemini-embedding-2", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Ett","Två"],"dimensions":256}""", ModelKind.Embedding);
        newest.Requests.Select(r => r.Path[(r.Path.LastIndexOf('/') + 1)..]).ShouldBe(["gemini-embedding-2:embedContent", "gemini-embedding-2:embedContent"]);
        newest.Requests.Select(r => r.Text).ShouldBe(["""{"content":{"parts":[{"text":"Ett"}]},"embedContentConfig":{"outputDimensionality":256}}""", """{"content":{"parts":[{"text":"Två"}]},"embedContentConfig":{"outputDimensionality":256}}"""], ignoreOrder: true);
        result.ShouldBeOfType<ProviderJsonResult>().Usage.InputTokens.ShouldBe(6);
    }

    [Theory]
    [InlineData("""{"model":"alias","input":"Hej","input_type":"search_query"}""", "input_type")]
    [InlineData("""{"model":"alias","input":"Mycket lång"}""", "input")]
    public async Task A_vector_of_something_else_than_the_client_sent_is_refused(string body, string param)
    {
        using var provider = OnVertex().Answers("""{"embedding":{"values":[0.5]},"truncated":true}""");
        var failure = (await provider.SendAsync(ProviderType.VertexAI, Vertex, "gemini-embedding-2", GatewayEndpoint.Embeddings, body, ModelKind.Embedding)).Failure();
        failure.StatusCode.ShouldBe(400);
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
    }

    /// <summary>A vector for each text of the call.</summary>
    private static HttpResponseMessage Predictions(FakeProvider.Sent request) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["predictions"] = new JsonArray([.. request.Json["instances"]!.AsArray().Select(_ => JsonNode.Parse("""{"embeddings":{"values":[0.5]}}"""))]),
        }.ToJsonString()),
    };

    private static string Texts(int count, int length) => new JsonObject
    {
        ["model"] = "alias",
        ["input"] = new JsonArray([.. Enumerable.Repeat(new string('a', length), count).Select(t => JsonValue.Create(t))]),
    }.ToJsonString();

    /// <summary>Sends a request with the parameter, which must arrive without it.</summary>
    private static async Task<FakeProvider> SentAsync(ProviderType type, string parameter, string value)
    {
        var gemini = type == ProviderType.Gemini;
        var provider = new FakeProvider { AuthMode = gemini ? ProviderAuthMode.Bearer : ProviderAuthMode.GoogleServiceAccount, Credential = ServiceAccount }.Answers(Completion);
        var model = gemini ? "gemini-4-flash" : "google/gemini-4-flash";
        await provider.SendAsync(type, gemini ? GeminiApi : Vertex, model, GatewayEndpoint.ChatCompletions, With(parameter, value));
        provider.Request.Text.ShouldBe($$"""{"model":"{{model}}","messages":[{"role":"user","content":"Hej"}]}""");
        return provider;
    }

    private static Task RefusedAsync(ProviderType type, string address, string parameter, string value, string param) => RefusedAsync(type, address, With(parameter, value), param);

    private static async Task RefusedAsync(ProviderType type, string address, JsonObject chat, string param)
    {
        using var provider = new FakeProvider();
        var failure = (await provider.SendAsync(type, address, "gemini-4-flash", GatewayEndpoint.ChatCompletions, chat)).Failure();
        failure.StatusCode.ShouldBe(400);
        failure.AnotherMayAccept.ShouldBeTrue();
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
        provider.Requests.ShouldBeEmpty();
    }

    private static JsonObject With(string parameter, string value)
    {
        var chat = JsonNode.Parse("""{"model":"alias","messages":[{"role":"user","content":"Hej"}]}""")!.AsObject();
        chat[parameter] = JsonNode.Parse(value);
        return chat;
    }
}

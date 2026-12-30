using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Amazon;
using Microsoft.Extensions.Time.Testing;

namespace Fors.Gateway.Tests;

/// <summary>What is sent to Amazon Bedrock for each kind of model, and what the client gets of the answer.</summary>
public sealed class BedrockAdapterTests
{
    private const string Runtime = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string Claude = "eu.anthropic.claude-sonnet-4-6";
    private const string Nova = "eu.amazon.nova-pro-v1:0";
    private const string AwsStream = "application/vnd.amazon.eventstream";
    private const string AccessKey = "AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private const string Hello = """{"model":"alias","messages":[{"role":"user","content":"Hej då"}]}""";
    private const string Message = """{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-4-6","content":[{"type":"text","text":"Hej"}],"stop_reason":"end_turn","usage":{"input_tokens":9,"output_tokens":2}}""";

    private static Task<ProviderResult> SendAsync(FakeProvider provider, string model, GatewayEndpoint endpoint, string body, ModelKind kind = ModelKind.Chat, string? baseModel = null, bool wantsUsage = false) =>
        provider.SendAsync(ProviderType.AmazonBedrock, Runtime, model, endpoint, body, kind, baseModel, wantsUsage);

    [Fact]
    public async Task Claude_gets_the_clients_own_request_through_InvokeModel()
    {
        using var provider = new FakeProvider().Answers(Message);
        var result = await SendAsync(provider, Claude, GatewayEndpoint.AnthropicMessages,
            """{"model":"alias","max_tokens":5,"stream":false,"messages":[{"role":"user","content":"Hej då"}],"thinking":{"type":"adaptive"}}""");

        provider.Request.Address.AbsoluteUri.ShouldBe(Runtime + "/model/eu.anthropic.claude-sonnet-4-6/invoke");
        provider.Request.Headers["Authorization"].ShouldBe("Bearer test-key");
        provider.Request.Text.ShouldBe("""{"anthropic_version":"bedrock-2023-05-31","max_tokens":5,"messages":[{"role":"user","content":"Hej då"}],"thinking":{"type":"adaptive"}}""");
        var answer = result.ShouldBeOfType<ProviderJsonResult>();
        Encoding.UTF8.GetString(answer.Body.Span).ShouldBe(Message); // as it was received
        answer.Usage.ShouldBe(new TokenUsage(9, 0, 2));
    }

    [Fact]
    public async Task Claude_answers_a_chat_completion()
    {
        using var provider = new FakeProvider().Answers(Message);
        var answer = (await SendAsync(provider, Claude, GatewayEndpoint.ChatCompletions, """{"model":"alias","max_tokens":5,"messages":[{"role":"system","content":"Kort."},{"role":"user","content":"Hej"}]}""")).Json();

        provider.Request.Text.ShouldBe("""{"anthropic_version":"bedrock-2023-05-31","system":"Kort.","messages":[{"role":"user","content":[{"type":"text","text":"Hej"}]}],"max_tokens":5}""");
        answer["object"]!.GetValue<string>().ShouldBe("chat.completion");
        answer["choices"]![0]!["message"]!["content"]!.GetValue<string>().ShouldBe("Hej");
    }

    [Fact]
    public async Task Claude_streams_in_AWSs_encoding_and_the_client_gets_Anthropics_events()
    {
        const string start = """{"type":"message_start","message":{"id":"m","usage":{"input_tokens":9,"output_tokens":1}}}""";
        const string delta = """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hej"}}""";
        const string end = """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":4}}""";
        using var provider = new FakeProvider().Answers([.. AwsTests.Chunk(start), .. AwsTests.Chunk(delta), .. AwsTests.Chunk(end), .. AwsTests.Chunk("""{"type":"message_stop"}""")], contentType: AwsStream);
        var result = await SendAsync(provider, Claude, GatewayEndpoint.AnthropicMessages, """{"model":"alias","max_tokens":5,"stream":true,"messages":[]}""");

        (await result.EventsAsync()).ShouldBe([new("message_start", start), new("content_block_delta", delta), new("message_delta", end), new("message_stop", """{"type":"message_stop"}""")]);
        provider.Request.Path.ShouldBe("/model/eu.anthropic.claude-sonnet-4-6/invoke-with-response-stream");
        provider.Request.Json.ContainsKey("stream").ShouldBeFalse(); // the address says it, and Bedrock refuses the field
        result.ShouldBeOfType<ProviderStreamResult>().Usage.ToTokenUsage(0).ShouldBe(new TokenUsage(9, 0, 4));
    }

    [Fact]
    public async Task A_picture_that_Bedrock_would_have_to_fetch_is_refused()
    {
        using var provider = new FakeProvider();
        var failure = (await SendAsync(provider, Claude, GatewayEndpoint.ChatCompletions,
            """{"model":"alias","messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"https://example.org/a.png"}}]}]}""")).Failure();
        failure.StatusCode.ShouldBe(400);
        failure.AnotherMayAccept.ShouldBeTrue(); // the next target of the alias may fetch it
        failure.Message().ShouldContain("cannot fetch pictures");
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_chat_model_goes_through_Converse()
    {
        using var provider = new FakeProvider().Answers(
            """{"output":{"message":{"role":"assistant","content":[{"text":"Hej"}]}},"stopReason":"end_turn","usage":{"inputTokens":4,"outputTokens":2,"totalTokens":6}}""",
            headers: ("x-amzn-RequestId", "1f4c"));
        var result = await SendAsync(provider, Nova, GatewayEndpoint.ChatCompletions, Hello);

        provider.Request.Address.AbsoluteUri.ShouldBe(Runtime + "/model/eu.amazon.nova-pro-v1%3A0/converse"); // one path segment
        provider.Request.Text.ShouldBe("""{"messages":[{"role":"user","content":[{"text":"Hej då"}]}]}""");
        var answer = result.Json();
        answer["id"]!.GetValue<string>().ShouldBe("chatcmpl-1f4c");
        answer["model"]!.GetValue<string>().ShouldBe(Nova);
        answer["choices"]![0]!["message"]!["content"]!.GetValue<string>().ShouldBe("Hej");
        result.ShouldBeOfType<ProviderJsonResult>().Usage.ShouldBe(new TokenUsage(4, 0, 2));
    }

    [Fact]
    public async Task Converse_streams_as_chat_completion_chunks()
    {
        using var provider = new FakeProvider().Answers(
            [
                .. AwsTests.Message("messageStart", """{"role":"assistant"}"""), .. AwsTests.Message("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"Hej"}}"""),
                .. AwsTests.Message("messageStop", """{"stopReason":"end_turn"}"""), .. AwsTests.Message("metadata", """{"usage":{"inputTokens":4,"outputTokens":2,"totalTokens":6}}"""),
            ], contentType: AwsStream);
        var result = await SendAsync(provider, Nova, GatewayEndpoint.ChatCompletions, """{"model":"alias","stream":true,"stream_options":{"include_usage":true},"messages":[{"role":"user","content":"Hej"}]}""", wantsUsage: true);

        var chunks = await result.EventsAsync();
        provider.Request.Path.ShouldBe("/model/eu.amazon.nova-pro-v1%3A0/converse-stream");
        chunks[^1].IsDone.ShouldBeTrue();
        var json = chunks[..^1].Select(c => JsonNode.Parse(c.Data)!).ToList();
        json.Select(c => c["choices"]!.AsArray() is [{ } choice] ? choice["delta"]!["content"]?.GetValue<string>() ?? choice["finish_reason"]?.GetValue<string>() : "usage").ShouldBe(["", "Hej", "stop", "usage"]);
        json[^1]["usage"]!["total_tokens"]!.GetValue<int>().ShouldBe(6);
        result.ShouldBeOfType<ProviderStreamResult>().Usage.ToTokenUsage(0).ShouldBe(new TokenUsage(4, 0, 2));
    }

    /// <summary>Nothing has reached the client yet, so another provider can answer instead.</summary>
    [Fact]
    public async Task A_stream_that_begins_with_an_exception_is_a_failure()
    {
        using var provider = new FakeProvider().Answers(AwsTests.Message("throttlingException", """{"message":"Too many tokens"}""", messageType: "exception"), contentType: AwsStream);
        var failure = (await SendAsync(provider, Nova, GatewayEndpoint.ChatCompletions, """{"model":"alias","stream":true,"messages":[{"role":"user","content":"Hej"}]}""")).Failure();
        failure.StatusCode.ShouldBe(429);
        failure.Kind.ShouldBe(FailureKind.Transient);
    }

    [Theory]
    [InlineData("us.openai.gpt-5.6-v1:0", GatewayEndpoint.ChatCompletions, "/openai/v1/chat/completions")]
    [InlineData("us.openai.gpt-5.6-v1:0", GatewayEndpoint.Responses, "/openai/v1/responses")]
    [InlineData("global.xai.grok-4-7", GatewayEndpoint.ChatCompletions, "/openai/v1/chat/completions")]
    [InlineData("openai.gpt-oss-120b-1:0", GatewayEndpoint.ChatCompletions, "/openai/v1/chat/completions")]
    public async Task OpenAIs_and_xAIs_models_are_called_through_the_OpenAI_compatible_API(string model, GatewayEndpoint endpoint, string path)
    {
        using var provider = new FakeProvider().Answers("""{"id":"1","choices":[],"usage":{"prompt_tokens":4,"completion_tokens":2}}""");
        var body = endpoint == GatewayEndpoint.Responses ? """{"model":"alias","input":"Hej då","seed":1}""" : """{"model":"alias","messages":[],"seed":1}""";
        await SendAsync(provider, model, endpoint, body);
        provider.Request.Path.ShouldBe(path);
        provider.Request.Text.ShouldBe(body.Replace("alias", model, StringComparison.Ordinal)); // as the client wrote it
    }

    [Theory]
    [InlineData(null, "/converse")] // an application inference profile says nothing about its model: Converse serves any
    [InlineData("anthropic.claude-sonnet-5-5", "/invoke")]
    [InlineData("claude-sonnet-5-5", "/invoke")]
    [InlineData("openai.gpt-5.6-v1:0", "/converse")] // the OpenAI-compatible API takes no ARN
    public async Task An_ARN_is_called_as_its_base_model_says(string? baseModel, string action)
    {
        using var provider = new FakeProvider().Answers(action == "/invoke" ? Message : """{"output":{"message":{"content":[{"text":"Hej"}]}},"stopReason":"end_turn"}""");
        await SendAsync(provider, "arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/a1b2c3", GatewayEndpoint.ChatCompletions, Hello, baseModel: baseModel);
        provider.Request.Path.ShouldBe("/model/arn%3Aaws%3Abedrock%3Aeu-north-1%3A123456789012%3Aapplication-inference-profile%2Fa1b2c3" + action);
    }

    [Theory]
    [InlineData(Claude, GatewayEndpoint.Embeddings, ModelKind.Chat)]
    [InlineData(Claude, GatewayEndpoint.Responses, ModelKind.Chat)]
    [InlineData(Nova, GatewayEndpoint.AnthropicMessages, ModelKind.Chat)]
    [InlineData(Nova, GatewayEndpoint.AnthropicCountTokens, ModelKind.Chat)]
    [InlineData("amazon.titan-embed-image-v1", GatewayEndpoint.Embeddings, ModelKind.Embedding)]
    [InlineData("amazon.nova-canvas-v1:0", GatewayEndpoint.ImageGenerations, ModelKind.Image)]
    public async Task What_a_model_does_not_serve_is_not_sent(string model, GatewayEndpoint endpoint, ModelKind kind)
    {
        using var provider = new FakeProvider();
        (await SendAsync(provider, model, endpoint, Hello, kind)).Failure().Reason.ShouldBe(ProviderFailure.EndpointNotSupported.Reason);
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_error_says_what_AWS_means_in_the_clients_format()
    {
        using var provider = new FakeProvider().Answers("""{"message":"The provided model identifier is invalid."}""", HttpStatusCode.BadRequest, headers: ("x-amzn-ErrorType", "ValidationException:http://internal.amazon.com/coral/"));
        var failure = (await SendAsync(provider, Claude, GatewayEndpoint.ChatCompletions, Hello)).Failure();
        failure.Cause.ShouldBe(ProviderFailureCause.ModelNotFound); // 400 to AWS, but nothing the client can correct
        failure.CanFallBack.ShouldBeTrue();
        JsonNode.Parse(failure.Body!)!["error"]!["type"]!.GetValue<string>().ShouldBe("not_found_error");
    }

    [Theory]
    [InlineData(AccessKey, false)]
    [InlineData(AccessKey + ":IQoJb3JpZ2luX2VjEA==", true)]
    public async Task An_access_key_signs_the_request(string credential, bool temporary)
    {
        var now = new DateTimeOffset(2026, 12, 25, 8, 30, 0, TimeSpan.Zero);
        using var provider = new FakeProvider(new FakeTimeProvider(now)) { AuthMode = ProviderAuthMode.AwsAccessKey, Credential = credential }.Answers("""{"output":{"message":{"content":[{"text":"Hej"}]}},"stopReason":"end_turn"}""");
        await SendAsync(provider, Nova, GatewayEndpoint.ChatCompletions, Hello);

        // Signed anew from what arrived, as AWS checks it.
        var sent = provider.Request;
        using var check = new HttpRequestMessage(HttpMethod.Post, sent.Address) { Content = new ByteArrayContent(sent.Body) };
        check.Content.Headers.TryAddWithoutValidation("Content-Type", sent.Headers["Content-Type"]);
        AwsAccessKey.TryParse(credential, out var key).ShouldBeTrue();
        AwsSignature.Sign(check, sent.Body, key!, "eu-north-1", now);
        sent.Headers["Authorization"].ShouldBe(check.Headers.GetValues("Authorization").Single());
        sent.Headers["Authorization"].ShouldStartWith("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20261225/eu-north-1/bedrock/aws4_request, SignedHeaders=content-type;host;x-amz-date");
        sent.Headers.ContainsKey("x-amz-security-token").ShouldBe(temporary);
        sent.Headers.Values.ShouldNotContain(value => value.Contains(key!.Secret, StringComparison.Ordinal)); // the secret itself is never sent
    }

    [Theory]
    [InlineData("test-key", Runtime, "credential_invalid")]
    [InlineData(AccessKey, "https://proxy.example.se/bedrock", "aws_region_unknown")]
    public async Task What_cannot_be_signed_is_not_sent(string credential, string address, string reason)
    {
        using var provider = new FakeProvider { AuthMode = ProviderAuthMode.AwsAccessKey, Credential = credential };
        var failure = (await provider.SendAsync(ProviderType.AmazonBedrock, address, Nova, GatewayEndpoint.ChatCompletions, Hello)).Failure();
        failure.Reason.ShouldBe(reason);
        failure.CanFallBack.ShouldBeTrue();
        provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Tokens_are_counted_at_the_runtime_endpoint_for_older_Claude_models()
    {
        using var provider = new FakeProvider().Answers("""{"inputTokens":17}""");
        var answer = await SendAsync(provider, Claude, GatewayEndpoint.AnthropicCountTokens, """{"model":"alias","messages":[{"role":"user","content":"Hej då"}]}""");

        provider.Request.Path.ShouldBe("/model/anthropic.claude-sonnet-4-6/count-tokens"); // the model itself, not the profile
        var body = provider.Request.Json["input"]!["invokeModel"]!["body"]!.GetValue<string>();
        Encoding.UTF8.GetString(Convert.FromBase64String(body)).ShouldBe("""{"max_tokens":1,"anthropic_version":"bedrock-2023-05-31","messages":[{"role":"user","content":"Hej då"}]}""");
        answer.Json().ToJsonString().ShouldBe("""{"input_tokens":17}""");
        answer.ShouldBeOfType<ProviderJsonResult>().Usage.ShouldBe(default); // a count, not consumption
    }

    [Theory]
    [InlineData(ProviderAuthMode.Bearer, "test-key")]
    [InlineData(ProviderAuthMode.AwsAccessKey, AccessKey)]
    public async Task Tokens_are_counted_at_the_other_endpoint_for_newer_ones(ProviderAuthMode auth, string credential)
    {
        using var provider = new FakeProvider { AuthMode = auth, Credential = credential }.Answers("""{"input_tokens":17}""");
        var answer = await SendAsync(provider, "eu.anthropic.claude-opus-5-5", GatewayEndpoint.AnthropicCountTokens, """{"model":"alias","messages":[{"role":"user","content":"Hej"}]}""");

        var sent = provider.Request;
        sent.Address.AbsoluteUri.ShouldBe("https://bedrock-mantle.eu-north-1.api.aws/anthropic/v1/messages/count_tokens");
        sent.Json["model"]!.GetValue<string>().ShouldBe("anthropic.claude-opus-5-5");
        sent.Headers["anthropic-version"].ShouldBe("2023-06-01");
        if (auth == ProviderAuthMode.Bearer)
        {
            sent.Headers["x-api-key"].ShouldBe(credential);
        }
        else
        {
            sent.Headers["Authorization"].ShouldContain("/eu-north-1/bedrock-mantle/aws4_request");
        }

        answer.Json().ToJsonString().ShouldBe("""{"input_tokens":17}""");
    }

    /// <summary>The key may lack the permission, or the network may not reach the other host, while every request is answered.</summary>
    [Fact]
    public async Task Counting_that_fails_at_the_other_endpoint_does_not_pause_the_provider()
    {
        using var provider = new FakeProvider().Answers("""{"error":{"type":"authentication_error","message":"invalid x-api-key"}}""", HttpStatusCode.Unauthorized);
        var failure = (await SendAsync(provider, "eu.anthropic.claude-opus-5-5", GatewayEndpoint.AnthropicCountTokens, """{"model":"alias","messages":[]}""")).Failure();
        failure.PausesProvider.ShouldBeFalse();
        failure.CountsAgainstCircuit.ShouldBeFalse();
        failure.Reason.ShouldBe("count_tokens:http_401");

        using var wrong = new FakeProvider().Answers("""{"type":"error","error":{"type":"invalid_request_error","message":"messages: at least one message is required"}}""", HttpStatusCode.BadRequest);
        var refused = (await SendAsync(wrong, "eu.anthropic.claude-opus-5-5", GatewayEndpoint.AnthropicCountTokens, """{"model":"alias","messages":[]}""")).Failure();
        refused.Kind.ShouldBe(FailureKind.ClientError); // the client's own mistake is said as it is
        refused.Message().ShouldContain("at least one message");
    }

    [Fact]
    public async Task Titan_embeds_one_text_at_a_time()
    {
        using var provider = new FakeProvider().Answers("""{"embedding":[0.5,-0.25],"inputTextTokenCount":3}""");
        var result = await SendAsync(provider, "amazon.titan-embed-text-v2:0", GatewayEndpoint.Embeddings, """{"model":"alias","input":["Ett","Två","Tre"],"dimensions":256}""", ModelKind.Embedding);

        provider.Requests.Select(r => r.Path).Distinct().ShouldBe(["/model/amazon.titan-embed-text-v2%3A0/invoke"]);
        provider.Requests.Select(r => r.Text).ShouldBe(["""{"inputText":"Ett","dimensions":256}""", """{"inputText":"Två","dimensions":256}""", """{"inputText":"Tre","dimensions":256}"""], ignoreOrder: true);
        result.Json().ToJsonString().ShouldBe("""
            {"object":"list","data":[{"object":"embedding","index":0,"embedding":[0.5,-0.25]},{"object":"embedding","index":1,"embedding":[0.5,-0.25]},{"object":"embedding","index":2,"embedding":[0.5,-0.25]}],"model":"amazon.titan-embed-text-v2:0","usage":{"prompt_tokens":9,"total_tokens":9}}
            """);
        result.ShouldBeOfType<ProviderJsonResult>().Usage.ShouldBe(new TokenUsage(9, 0, 0));
    }

    [Fact]
    public async Task Cohere_embeds_96_texts_at_a_time_in_the_order_of_the_request()
    {
        using var provider = new EmbeddingsByText();
        var texts = Enumerable.Range(0, 200).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var body = new JsonObject { ["model"] = "alias", ["input"] = new JsonArray([.. texts.Select(t => JsonValue.Create(t))]), ["encoding_format"] = "base64", ["input_type"] = "search_query", ["dimensions"] = 1 };
        var result = await SendAsync(provider.Fake, "cohere.embed-v4:0", GatewayEndpoint.Embeddings, body.ToJsonString(), ModelKind.Embedding);

        provider.Batches.Select(b => b["texts"]!.AsArray().Count).Order().ShouldBe([8, 96, 96]);
        provider.Batches.ShouldAllBe(b => b["input_type"]!.GetValue<string>() == "search_query" && b["truncate"]!.GetValue<string>() == "NONE" && b["output_dimension"]!.GetValue<int>() == 1);
        var data = result.Json()["data"]!.AsArray();
        data.Select(d => BitConverter.ToSingle(Convert.FromBase64String(d!["embedding"]!.GetValue<string>()))).ShouldBe(texts.Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)));
        data.Select(d => d!["index"]!.GetValue<int>()).ShouldBe(Enumerable.Range(0, 200));
        result.ShouldBeOfType<ProviderJsonResult>().Usage.InputTokens.ShouldBe(200); // from the header of each answer
    }

    /// <summary>The client did not ask for what a request policy added. A length that the model does not have is still refused: other vectors are of no use.</summary>
    [Fact]
    public async Task An_embeddings_request_is_not_refused_for_a_setting_that_a_policy_added()
    {
        var policy = new HashSet<string> { "truncation", "dimensions" };
        using var provider = new FakeProvider { PolicyParameters = policy }.Answers("""{"embedding":[0.5],"inputTextTokenCount":3}""");
        var result = await SendAsync(provider, "amazon.titan-embed-text-v2:0", GatewayEndpoint.Embeddings, """{"model":"a","input":"Hej","truncation":true,"dimensions":256}""", ModelKind.Embedding);
        result.ShouldBeOfType<ProviderJsonResult>().StatusCode.ShouldBe(200);
        provider.Request.Text.ShouldBe("""{"inputText":"Hej","dimensions":256}""");
        provider.Ignored.ShouldBe(["truncation"]);

        using var older = new FakeProvider { PolicyParameters = policy };
        var failure = (await SendAsync(older, "amazon.titan-embed-text-v1", GatewayEndpoint.Embeddings, """{"model":"a","input":"Hej","dimensions":256}""", ModelKind.Embedding)).Failure();
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe("dimensions");
    }

    [Theory]
    [InlineData("cohere.embed-multilingual-v3", """{"model":"a","input":"Hej","dimensions":256}""", "dimensions")]
    [InlineData("amazon.titan-embed-text-v1", """{"model":"a","input":"Hej","dimensions":256}""", "dimensions")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":[1,2,3]}""", "input")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":[]}""", "input")]
    [InlineData("cohere.embed-v4:0", """{"model":"a"}""", "input")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":{"text":"Hej"}}""", "input")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":"Hej","dimensions":0}""", "dimensions")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":"Hej","encoding_format":"int8"}""", "encoding_format")]
    [InlineData("cohere.embed-v4:0", """{"model":"a","input":"Hej","images":["x"]}""", "images")]
    public async Task An_embeddings_request_the_model_cannot_take_is_refused_by_name(string model, string body, string param)
    {
        using var provider = new FakeProvider();
        var failure = (await SendAsync(provider, model, GatewayEndpoint.Embeddings, body, ModelKind.Embedding)).Failure();
        failure.StatusCode.ShouldBe(400);
        JsonNode.Parse(failure.Body!)!["error"]!["param"]!.GetValue<string>().ShouldBe(param);
        provider.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"embedding":[0.5]}""", 200, null)]
    [InlineData("""{"embeddings":{"float":[[0.5]]}}""", 200, null)]
    [InlineData("""{"embeddings":[[0.5],[0.5]]}""", 502, "invalid_json")]
    [InlineData("""{"message":"?"}""", 502, "invalid_json")]
    [InlineData("""{"embedding":"text"}""", 502, "invalid_json")]
    [InlineData("""{"embedding":["text"]}""", 502, "invalid_json")]
    [InlineData("[]", 502, "invalid_json")]
    [InlineData("<html>", 502, "invalid_json")]
    public async Task An_embeddings_answer_is_checked(string answer, int status, string? reason)
    {
        using var provider = new FakeProvider().Answers(answer);
        var result = await SendAsync(provider, "cohere.embed-v4:0", GatewayEndpoint.Embeddings, """{"model":"a","input":"Hej","encoding_format":"base64"}""", ModelKind.Embedding);
        if (reason is null)
        {
            var json = result.ShouldBeOfType<ProviderJsonResult>();
            json.StatusCode.ShouldBe(status);
            json.Usage.InputTokens.ShouldBeGreaterThan(0); // estimated, as the provider reported none
        }
        else
        {
            result.Failure().StatusCode.ShouldBe(status);
            result.Failure().Reason.ShouldBe(reason);
        }
    }

    [Fact]
    public async Task One_failed_call_fails_the_embeddings_and_stops_the_rest()
    {
        using var provider = new FakeProvider().Answers("""{"embedding":[0.5]}""").Answers("""{"message":"Too many requests"}""", HttpStatusCode.TooManyRequests, headers: [("x-amzn-errortype", "ThrottlingException"), ("Retry-After", "2")]);
        var input = new JsonArray([.. Enumerable.Repeat("Hej", 200).Select(t => JsonValue.Create(t))]);
        var failure = (await provider.SendAsync(ProviderType.AmazonBedrock, Runtime, "amazon.titan-embed-text-v2:0", GatewayEndpoint.Embeddings, new JsonObject { ["model"] = "a", ["input"] = input }, ModelKind.Embedding)).Failure();
        failure.Cause.ShouldBe(ProviderFailureCause.RateLimited);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(2));
        provider.Requests.Count.ShouldBeLessThan(30);
    }

    /// <summary>Answers each text with a vector that holds the number the text is, so that a mixed-up order shows.</summary>
    [Theory]
    [InlineData(2048, true)]
    [InlineData(2049, false)]
    public async Task A_request_has_at_most_as_many_texts_as_OpenAI_allows(int texts, bool accepted)
    {
        using var provider = new EmbeddingsByText();
        var body = new JsonObject { ["model"] = "a", ["input"] = new JsonArray([.. Enumerable.Range(0, texts).Select(i => JsonValue.Create(i.ToString(System.Globalization.CultureInfo.InvariantCulture)))]) };

        var result = await SendAsync(provider.Fake, "cohere.embed-v4:0", GatewayEndpoint.Embeddings, body.ToJsonString(), ModelKind.Embedding);

        if (accepted)
        {
            result.Json()["data"]!.AsArray().Count.ShouldBe(texts);
            return;
        }

        result.Failure().StatusCode.ShouldBe(400);
        provider.Fake.Requests.ShouldBeEmpty();
    }

    private sealed class EmbeddingsByText : IDisposable
    {
        public EmbeddingsByText() => Fake = new FakeProvider { Answer = Respond };

        public FakeProvider Fake { get; }

        public List<JsonObject> Batches { get; } = [];

        public void Dispose() => Fake.Dispose();

        private HttpResponseMessage Respond(FakeProvider.Sent request)
        {
            Batches.Add(request.Json);
            var texts = request.Json["texts"]!.AsArray().Select(t => t!.GetValue<string>()).ToList();
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"embeddings":[{{string.Join(',', texts.Select(t => $"[{t}]"))}}],"response_type":"embeddings_floats"}""", Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("x-amzn-bedrock-input-token-count", JsonSerializer.Serialize(texts.Count));
            return response;
        }
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Requests;

namespace Fors.Domain.Tests;

public sealed class RequestPolicyTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static Dictionary<string, JsonElement> Parameters(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static readonly RequestPolicy Policy = new()
    {
        MaxOutputTokens = 500,
        SystemPrompt = "Svara på svenska.",
        Defaults = new Dictionary<string, JsonElement> { ["temperature"] = Json("0.2"), ["reasoning_effort"] = Json("\"low\"") },
        Overrides = new Dictionary<string, JsonElement> { ["user"] = Json("\"municipal\"") },
    };

    [Fact]
    public void Chat_gets_the_system_prompt_first_a_capped_output_and_parameters()
    {
        var body = JsonNode.Parse("""{"model":"m","messages":[{"role":"user","content":"Hej"}],"max_tokens":4000,"temperature":0.9,"user":"client"}""")!.AsObject();
        RequestPolicies.Apply(body, GatewayEndpoint.ChatCompletions, Policy).ShouldBe(Policy.SystemPrompt!.Length);
        body["messages"]![0]!["role"]!.GetValue<string>().ShouldBe("system");
        body["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("Svara på svenska.");
        body["messages"]![1]!["content"]!.GetValue<string>().ShouldBe("Hej");
        body["max_tokens"]!.GetValue<int>().ShouldBe(500);
        body["temperature"]!.GetValue<double>().ShouldBe(0.9); // a default does not replace what the client sent
        body["reasoning_effort"]!.GetValue<string>().ShouldBe("low");
        body["user"]!.GetValue<string>().ShouldBe("municipal"); // an override does
    }

    /// <summary>What the client sent itself is not the policy's, unless the policy replaced it.</summary>
    [Fact]
    public void Tells_which_parameters_it_set()
    {
        var policy = Policy with { Overrides = new Dictionary<string, JsonElement> { ["user"] = Json("\"municipal\""), ["model"] = Json("\"other\"") } };
        var body = JsonNode.Parse("""{"model":"m","messages":[],"temperature":0.9,"user":"client"}""")!.AsObject();
        var written = new HashSet<string>(StringComparer.Ordinal);
        RequestPolicies.Apply(body, GatewayEndpoint.ChatCompletions, policy, written);
        written.Order(StringComparer.Ordinal).ShouldBe(["reasoning_effort", "user"]);
    }

    [Fact]
    public void Output_cap_is_set_when_the_client_asks_for_none_and_kept_when_it_asks_for_less()
    {
        var none = JsonNode.Parse("""{"model":"m","input":"Hej"}""")!.AsObject();
        RequestPolicies.Apply(none, GatewayEndpoint.Responses, new RequestPolicy { MaxOutputTokens = 300 });
        none["max_output_tokens"]!.GetValue<int>().ShouldBe(300);

        var less = JsonNode.Parse("""{"model":"m","messages":[],"max_completion_tokens":100}""")!.AsObject();
        RequestPolicies.Apply(less, GatewayEndpoint.ChatCompletions, new RequestPolicy { MaxOutputTokens = 300 });
        less["max_completion_tokens"]!.GetValue<int>().ShouldBe(100);
        less["max_tokens"].ShouldBeNull();
    }

    [Fact]
    public void Responses_and_messages_prepend_to_their_own_instructions()
    {
        var responses = JsonNode.Parse("""{"model":"m","input":"Hej","instructions":"Be brief."}""")!.AsObject();
        RequestPolicies.Apply(responses, GatewayEndpoint.Responses, Policy);
        responses["instructions"]!.GetValue<string>().ShouldBe("Svara på svenska.\n\nBe brief.");

        var text = JsonNode.Parse("""{"model":"m","system":"Be brief.","messages":[],"max_tokens":50}""")!.AsObject();
        RequestPolicies.Apply(text, GatewayEndpoint.AnthropicMessages, Policy);
        text["system"]!.GetValue<string>().ShouldBe("Svara på svenska.\n\nBe brief.");

        var blocks = JsonNode.Parse("""{"model":"m","system":[{"type":"text","text":"Be brief.","cache_control":{"type":"ephemeral"}}],"messages":[]}""")!.AsObject();
        RequestPolicies.Apply(blocks, GatewayEndpoint.AnthropicMessages, Policy);
        blocks["system"]!.AsArray().Select(b => b!["text"]!.GetValue<string>()).ShouldBe(["Svara på svenska.", "Be brief."]);
        blocks["system"]![1]!["cache_control"].ShouldNotBeNull(); // the client's cache marker stays where it was
    }

    [Fact]
    public void Token_counting_gets_only_the_prompt_and_embeddings_only_parameters()
    {
        var count = JsonNode.Parse("""{"model":"m","messages":[]}""")!.AsObject();
        RequestPolicies.Apply(count, GatewayEndpoint.AnthropicCountTokens, Policy);
        count["system"]!.GetValue<string>().ShouldBe("Svara på svenska.");
        count["max_tokens"].ShouldBeNull();
        count["temperature"].ShouldBeNull();

        var embedding = JsonNode.Parse("""{"model":"m","input":"Hej"}""")!.AsObject();
        RequestPolicies.Apply(embedding, GatewayEndpoint.Embeddings, Policy).ShouldBe(0);
        embedding.ToJsonString().ShouldBe("""{"model":"m","input":"Hej","user":"municipal"}""");
    }

    /// <summary>OpenAI, Amazon and Google refuse an embeddings request with a temperature, and so a policy that is meant for chat stopped them all.</summary>
    [Theory]
    [InlineData(GatewayEndpoint.Embeddings, "something_new user")]
    [InlineData(GatewayEndpoint.ImageGenerations, "n safety_identifier something_new user")]
    [InlineData(GatewayEndpoint.AudioSpeech, "something_new")]
    [InlineData(GatewayEndpoint.Rerank, "something_new")]
    [InlineData(GatewayEndpoint.DocumentConversion, "something_new")]
    [InlineData(GatewayEndpoint.SystemOne, "something_new")]
    [InlineData(GatewayEndpoint.Forecast, "something_new")]
    [InlineData(GatewayEndpoint.AudioTranscriptions, "")]
    [InlineData(GatewayEndpoint.ImageEdits, "")]
    public void Settings_for_text_go_only_to_requests_that_write_text(GatewayEndpoint endpoint, string expected)
    {
        // Everything that OpenAI's Chat Completions has and a policy may set, what other servers and APIs have for text, and a name nobody knows.
        const string Settings = """
            {"audio":{},"frequency_penalty":0.5,"function_call":"auto","functions":[],"logit_bias":{},"logprobs":true,"metadata":{},"modalities":["text"],"moderation":{},"n":1,
             "parallel_tool_calls":false,"prediction":{},"presence_penalty":0.5,"prompt_cache_key":"k","prompt_cache_options":{},"prompt_cache_retention":"24h","reasoning_effort":"low",
             "response_format":{"type":"json_object"},"safety_identifier":"s","seed":1,"service_tier":"flex","stop":"X","temperature":0.2,"top_logprobs":2,"top_p":0.9,"user":"u","verbosity":"low",
             "chat_template_kwargs":{},"extra_body":{},"min_p":0.1,"repetition_penalty":1.1,"top_k":40,"thinking":{},"output_config":{},"output_format":{},"speed":"fast","stop_sequences":["X"],
             "reasoning":{},"text":{},"something_new":1}
            """;
        Written(endpoint, Settings).ShouldBe(expected);
        Written(GatewayEndpoint.ChatCompletions, Settings).Split(' ').Length.ShouldBe(Parameters(Settings).Count);
    }

    /// <summary>And the other way round: a policy that makes pictures cheaper, or vectors shorter, stopped every chat request to OpenAI.</summary>
    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, "something_new")]
    [InlineData(GatewayEndpoint.Responses, "something_new")]
    [InlineData(GatewayEndpoint.AnthropicMessages, "something_new")]
    [InlineData(GatewayEndpoint.Embeddings, "dimensions encoding_format input_type something_new")]
    [InlineData(GatewayEndpoint.ImageGenerations, "moderation output_compression output_format partial_images quality response_format size something_new style")]
    [InlineData(GatewayEndpoint.AudioSpeech, "output_format response_format something_new speed stream_format voice")]
    [InlineData(GatewayEndpoint.DocumentConversion, "quality something_new")]
    [InlineData(GatewayEndpoint.Rerank, "something_new")]
    public void Settings_for_something_else_do_not_go_to_chat(GatewayEndpoint endpoint, string expected) => Written(endpoint, """
        {"dimensions":256,"encoding_format":"float","input_type":"search_query","moderation":"low","output_compression":80,"output_format":"webp","partial_images":1,"quality":"low",
         "response_format":"b64_json","size":"1024x1024","style":"natural","speed":1.5,"stream_format":"audio","voice":"anna","something_new":1}
        """).ShouldBe(expected);

    /// <summary>A forced null takes a parameter away, whichever of its meanings the client had in mind.</summary>
    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, "moderation output_format response_format speed")]
    [InlineData(GatewayEndpoint.ImageGenerations, "moderation output_format response_format speed")]
    public void Null_reaches_every_request_that_may_have_the_name(GatewayEndpoint endpoint, string expected) =>
        Written(endpoint, """{"moderation":null,"output_format":null,"response_format":null,"speed":null}""").ShouldBe(expected);

    /// <summary>The names of what a policy with these settings adds to a request, the same whether they are defaults or forced.</summary>
    private static string Written(GatewayEndpoint endpoint, string settings)
    {
        var results = new[] { new RequestPolicy { Defaults = Parameters(settings) }, new RequestPolicy { Overrides = Parameters(settings) } }.Select(policy =>
        {
            var body = new JsonObject { ["model"] = "m" };
            var written = new HashSet<string>();
            RequestPolicies.Apply(body, endpoint, policy, written);
            var names = string.Join(' ', body.Select(p => p.Key).Where(name => name != "model").Order(StringComparer.Ordinal));
            string.Join(' ', written.Order(StringComparer.Ordinal)).ShouldBe(names);
            return names;
        }).ToList();
        results[1].ShouldBe(results[0]);
        return results[0];
    }

    /// <summary>The same setting has another name and place in the Responses API, and OpenAI refuses Chat Completions' name there.</summary>
    [Theory]
    [InlineData("{}", """{"reasoning":{"effort":"low"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""", """{"reasoning":{"effort":"low"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""")]
    [InlineData("""{"reasoning":{"effort":"high","summary":"auto"},"text":{"verbosity":"high"}}""",
        """{"reasoning":{"effort":"high","summary":"auto"},"text":{"verbosity":"high","format":{"type":"json_object"}}}""",
        """{"reasoning":{"effort":"low","summary":"auto"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""")]
    [InlineData("""{"reasoning":{"summary":"auto"},"text":null}""",
        """{"reasoning":{"summary":"auto","effort":"low"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""",
        """{"reasoning":{"summary":"auto","effort":"low"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""")]
    // Of the wrong type: the provider tells the client, unless the policy decides anyway.
    [InlineData("""{"reasoning":"high","text":5}""", """{"reasoning":"high","text":5}""", """{"reasoning":{"effort":"low"},"text":{"verbosity":"low","format":{"type":"json_object"}}}""")]
    public void Responses_gets_a_setting_where_it_has_it(string request, string withDefaults, string withOverrides)
    {
        var settings = Parameters("""{"reasoning_effort":"low","verbosity":"low","response_format":{"type":"json_object"}}""");
        foreach (var (policy, expected) in new[] { (new RequestPolicy { Defaults = settings }, withDefaults), (new RequestPolicy { Overrides = settings }, withOverrides) })
        {
            var body = JsonNode.Parse(request)!.AsObject();
            var written = new HashSet<string>();
            RequestPolicies.Apply(body, GatewayEndpoint.Responses, policy, written);
            body.ToJsonString().ShouldBe(expected);
            written.ShouldBeEmpty(); // nothing under a name that the model may not have
        }
    }

    [Fact]
    public void Null_takes_a_setting_out_of_a_Responses_request()
    {
        var policy = new RequestPolicy { Overrides = Parameters("""{"reasoning_effort":null,"response_format":null}""") };
        var body = JsonNode.Parse("""{"reasoning":{"effort":"high","summary":"auto"},"text":{"format":{"type":"json_object"}}}""")!.AsObject();
        RequestPolicies.Apply(body, GatewayEndpoint.Responses, policy);
        body.ToJsonString().ShouldBe("""{"reasoning":{"summary":"auto"},"text":{}}""");

        var empty = new JsonObject();
        RequestPolicies.Apply(empty, GatewayEndpoint.Responses, policy);
        empty.ShouldBeEmpty();
    }

    [Fact]
    public void A_schema_is_written_as_the_Responses_API_has_it()
    {
        var body = new JsonObject();
        RequestPolicies.Apply(body, GatewayEndpoint.Responses, new RequestPolicy
        {
            Overrides = Parameters("""{"response_format":{"type":"json_schema","json_schema":{"name":"svar","strict":true,"schema":{"type":"object"}}}}"""),
        });
        body.ToJsonString().ShouldBe("""{"text":{"format":{"type":"json_schema","name":"svar","strict":true,"schema":{"type":"object"}}}}""");
    }

    /// <summary>The level depends on the model, so the adapter translates it; here is decided whether the policy or the client does.</summary>
    [Theory]
    [InlineData("{}", """{"reasoning_effort":"low"}""", """{"reasoning_effort":"low"}""")]
    [InlineData("""{"output_config":{"effort":"max"}}""", """{"output_config":{"effort":"max"}}""", """{"output_config":{"effort":"max"},"reasoning_effort":"low"}""")]
    [InlineData("""{"output_config":{"format":{}}}""", """{"output_config":{"format":{}},"reasoning_effort":"low"}""", """{"output_config":{"format":{}},"reasoning_effort":"low"}""")]
    public void A_default_effort_gives_way_to_the_one_in_a_Messages_request(string request, string withDefaults, string withOverrides)
    {
        var settings = Parameters("""{"reasoning_effort":"low"}""");
        foreach (var (policy, expected) in new[] { (new RequestPolicy { Defaults = settings }, withDefaults), (new RequestPolicy { Overrides = settings }, withOverrides) })
        {
            var body = JsonNode.Parse(request)!.AsObject();
            RequestPolicies.Apply(body, GatewayEndpoint.AnthropicMessages, policy);
            body.ToJsonString().ShouldBe(expected);
        }
    }

    [Fact]
    public void Key_values_win_over_the_team_and_parameters_merge_by_name()
    {
        var team = new RequestPolicy
        {
            MaxOutputTokens = 1000, SystemPrompt = "Team prompt",
            Defaults = new Dictionary<string, JsonElement> { ["temperature"] = Json("0.2"), ["top_p"] = Json("0.9") },
        };
        var key = new RequestPolicy { MaxOutputTokens = 200, Defaults = new Dictionary<string, JsonElement> { ["temperature"] = Json("0") } };

        var merged = RequestPolicy.Merge(team, key)!;
        merged.MaxOutputTokens.ShouldBe(200);
        merged.SystemPrompt.ShouldBe("Team prompt");
        merged.Defaults!["temperature"].GetDouble().ShouldBe(0);
        merged.Defaults["top_p"].GetDouble().ShouldBe(0.9);

        RequestPolicy.Merge(null, null).ShouldBeNull();
        RequestPolicy.Merge(new RequestPolicy(), new RequestPolicy()).ShouldBeNull();
        RequestPolicy.Merge(team, null).ShouldBeSameAs(team);
    }

    [Fact]
    public void Policies_cannot_touch_the_conversation_or_the_model()
    {
        var policy = new RequestPolicy
        {
            MaxOutputTokens = 0,
            SystemPrompt = new string('x', RequestPolicy.MaxSystemPromptLength + 1),
            Overrides = new Dictionary<string, JsonElement> { ["model"] = Json("\"gpt\""), ["max_tokens"] = Json("5") },
        };
        var problems = policy.Validate().ToList();
        problems.Count.ShouldBe(4);
        problems.ShouldContain(p => p.Contains("'model'", StringComparison.Ordinal));
        problems.ShouldContain(p => p.Contains("Max output tokens", StringComparison.Ordinal) && p.Contains("'max_tokens'", StringComparison.Ordinal));

        // Provider tools and storage are the key's own permission, checked before the policy: a policy cannot add them.
        var sneaky = new RequestPolicy
        {
            Overrides = new Dictionary<string, JsonElement> { ["tools"] = Json("""[{"type":"web_search"}]"""), ["store"] = Json("true") },
        };
        sneaky.Validate().Count().ShouldBe(2);

        // Google takes them in extra_body, beside settings that a policy may well set.
        new RequestPolicy { Overrides = new Dictionary<string, JsonElement> { ["extra_body"] = Json("""{"google":{"tools":[{"google_search":{}}]}}""") } }
            .Validate().ShouldHaveSingleItem().ShouldContain("'extra_body.google.tools'");
        new RequestPolicy { Defaults = new Dictionary<string, JsonElement> { ["extra_body"] = Json("""{"google":{"thinking_config":{"thinking_budget":0}}}""") } }
            .Validate().ShouldBeEmpty();

        // A rerank request's query and documents are content: a policy cannot replace them.
        new RequestPolicy { Overrides = new Dictionary<string, JsonElement> { ["query"] = Json("\"x\""), ["documents"] = Json("[]") } }
            .Validate().Count().ShouldBe(2);
        var request = JsonNode.Parse("""{"model":"m","input":"Hej","store":false}""")!.AsObject();
        RequestPolicies.Apply(request, GatewayEndpoint.Responses, sneaky);
        request["tools"].ShouldBeNull();
        request["store"]!.GetValue<bool>().ShouldBeFalse();

        // Even if a stored policy holds one, it is not applied.
        var body = JsonNode.Parse("""{"model":"chosen","messages":[]}""")!.AsObject();
        RequestPolicies.Apply(body, GatewayEndpoint.ChatCompletions, new RequestPolicy { Overrides = policy.Overrides });
        body["model"]!.GetValue<string>().ShouldBe("chosen");
    }

    [Theory]
    [InlineData(GatewayEndpoint.ChatCompletions, """{"model":"m","messages":[{"role":"user","content":"Hej"}],"max_tokens":4000}""")]
    [InlineData(GatewayEndpoint.ChatCompletions, """{"model":"m","messages":[{"role":"user","content":"Hej"}],"max_completion_tokens":100}""")]
    [InlineData(GatewayEndpoint.ChatCompletions, """{"model":"m","messages":[{"role":"user","content":"Hej"}],"max_tokens":0}""")]
    [InlineData(GatewayEndpoint.ChatCompletions, """{"model":"m","prompt":"no messages"}""")]
    [InlineData(GatewayEndpoint.Responses, """{"model":"m","input":"Hej","instructions":"Var kort."}""")]
    [InlineData(GatewayEndpoint.AnthropicMessages, """{"model":"m","system":[{"type":"text","text":"x"}],"messages":[],"max_tokens":9000}""")]
    [InlineData(GatewayEndpoint.AnthropicCountTokens, """{"model":"m","messages":[]}""")]
    [InlineData(GatewayEndpoint.ImageGenerations, """{"model":"m","prompt":"en katt","n":2}""")]
    [InlineData(GatewayEndpoint.ImageGenerations, """{"model":"m","prompt":"en katt"}""")]
    [InlineData(GatewayEndpoint.Embeddings, """{"model":"m","input":"Hej"}""")]
    public void Preview_tells_the_estimate_what_Apply_will_do_without_changing_the_body(GatewayEndpoint endpoint, string json)
    {
        var policy = Policy with
        {
            MaxOutputTokens = 300,
            Defaults = new Dictionary<string, JsonElement> { ["n"] = Json("3") },
            Overrides = new Dictionary<string, JsonElement> { ["user"] = Json("\"municipal\"") },
        };
        var body = JsonNode.Parse(json)!.AsObject();
        var applied = body.DeepClone().AsObject();
        var added = RequestPolicies.Apply(applied, endpoint, policy);

        var (characters, counts) = RequestPolicies.Preview(body, endpoint, policy);

        body.ToJsonString().ShouldBe(json);
        characters.ShouldBe(added);
        RequestRewriter.RequestedMaxOutputTokens(counts).ShouldBe(RequestRewriter.RequestedMaxOutputTokens(applied));
        RequestRewriter.RequestedImageCount(counts).ShouldBe(RequestRewriter.RequestedImageCount(applied));
    }

    [Fact]
    public void Preview_without_a_policy_reads_the_body_itself()
    {
        var body = JsonNode.Parse("""{"model":"m","messages":[],"max_tokens":10}""")!.AsObject();
        var (characters, counts) = RequestPolicies.Preview(body, GatewayEndpoint.ChatCompletions, null);
        characters.ShouldBe(0);
        counts.ShouldBeSameAs(body);
    }
}

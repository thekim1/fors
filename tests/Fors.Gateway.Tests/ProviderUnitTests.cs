using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Anthropic;

namespace Fors.Gateway.Tests;

public sealed class ProviderUnitTests
{
    [Fact]
    public void Anthropic_request_maps_system_tools_images_and_consecutive_roles()
    {
        var chat = JsonNode.Parse("""
            {"model":"alias","messages":[
              {"role":"system","content":"Instructions"},
              {"role":"developer","content":"More instructions"},
              {"role":"user","content":[{"type":"text","text":"Question"},{"type":"image_url","image_url":{"url":"data:image/png;base64,YWJj"}}]},
              {"role":"assistant","content":null,"tool_calls":[{"id":"call1","function":{"name":"lookup","arguments":"{\"value\":1}"}}]},
              {"role":"tool","tool_call_id":"call1","content":"Result"},
              {"role":"user","content":"Next question"}],
             "max_completion_tokens":123,"stream":true,"stop":["END"],
             "tools":[{"type":"function","function":{"name":"lookup","description":"Lookup","parameters":{"type":"object"}}}],
             "tool_choice":{"type":"function","function":{"name":"lookup"}}}
            """)!.AsObject();
        var output = AnthropicRequestTranslator.Translate(chat, "claude-opus-5");
        output["model"]!.GetValue<string>().ShouldBe("claude-opus-5");
        output["system"]!.GetValue<string>().ShouldBe("Instructions\n\nMore instructions");
        output["max_tokens"]!.GetValue<int>().ShouldBe(123);
        output["stream"]!.GetValue<bool>().ShouldBeTrue();
        output["messages"]!.AsArray().Count.ShouldBe(3);
        output["messages"]![0]!["content"]![1]!["source"]!["data"]!.GetValue<string>().ShouldBe("YWJj");
        output["messages"]![1]!["content"]![0]!["input"]!["value"]!.GetValue<int>().ShouldBe(1);
        output["messages"]![2]!["content"]!.AsArray().Count.ShouldBe(2);
        output["tool_choice"]!["type"]!.GetValue<string>().ShouldBe("tool");
        output["tools"]![0]!["input_schema"]!["type"]!.GetValue<string>().ShouldBe("object");
        chat["model"]!.GetValue<string>().ShouldBe("alias");
    }

    [Fact]
    public void Anthropic_request_maps_pdf_and_text_files_to_documents()
    {
        var chat = JsonNode.Parse("""
            {"model":"alias","messages":[{"role":"user","content":[
              {"type":"file","file":{"filename":"beslut.pdf","file_data":"data:application/pdf;base64,JVBERi0="}},
              {"type":"file","file":{"filename":"notes.txt","file_data":"data:text/plain;base64,aGVqIGTDpQ=="}},
              {"type":"file","file":{"filename":"bare.pdf","file_data":"JVBERi0="}}]}]}
            """)!.AsObject();
        var blocks = AnthropicRequestTranslator.Translate(chat, "claude")["messages"]![0]!["content"]!.AsArray();
        blocks.Count.ShouldBe(3);
        blocks[0]!["type"]!.GetValue<string>().ShouldBe("document");
        blocks[0]!["title"]!.GetValue<string>().ShouldBe("beslut.pdf");
        blocks[0]!["source"]!.ToJsonString().ShouldBe("""{"type":"base64","media_type":"application/pdf","data":"JVBERi0="}""");
        blocks[1]!["source"]!["type"]!.GetValue<string>().ShouldBe("text");
        blocks[1]!["source"]!["data"]!.GetValue<string>().ShouldBe("hej då");
        blocks[2]!["source"]!["media_type"]!.GetValue<string>().ShouldBe("application/pdf");
    }

    [Theory]
    [InlineData("end_turn", "stop")]
    [InlineData("stop_sequence", "stop")]
    [InlineData("max_tokens", "length")]
    [InlineData("model_context_window_exceeded", "length")]
    [InlineData("schema_enforcement_failed", "length")]
    [InlineData("tool_use", "tool_calls")]
    [InlineData("refusal", "content_filter")]
    public void Anthropic_response_maps_tools_usage_and_stop_reason(string stopReason, string expected)
    {
        var message = JsonNode.Parse("""
            {"id":"msg1","model":"claude","content":[{"type":"text","text":"Answer"},{"type":"tool_use","id":"t1","name":"lookup","input":{"id":1}}],
             "usage":{"input_tokens":10,"cache_read_input_tokens":5,"cache_creation_input_tokens":2,"output_tokens":3}}
            """)!.AsObject();
        message["stop_reason"] = stopReason;
        var output = AnthropicTranslator.ToChatCompletion(message, 123);
        output["created"]!.GetValue<long>().ShouldBe(123);
        output["choices"]![0]!["finish_reason"]!.GetValue<string>().ShouldBe(expected);
        output["choices"]![0]!["message"]!["tool_calls"]![0]!["function"]!["arguments"]!.GetValue<string>().ShouldBe("""{"id":1}""");
        output["usage"]!["prompt_tokens"]!.GetValue<long>().ShouldBe(17);
        output["usage"]!["prompt_tokens_details"]!["cached_tokens"]!.GetValue<long>().ShouldBe(5);
    }

    [Theory]
    [InlineData("""{"prompt_tokens":100,"completion_tokens":20,"prompt_tokens_details":{"cached_tokens":10}}""", 100, 10, 20, 0)]
    [InlineData("""{"input_tokens":30,"output_tokens":4,"input_tokens_details":{"cached_tokens":5}}""", 30, 5, 4, 0)]
    [InlineData("""{"input_tokens":10,"output_tokens":3,"cache_read_input_tokens":5,"cache_creation_input_tokens":2}""", 17, 5, 3, 2)]
    [InlineData("""{"input_tokens":10,"output_tokens":3}""", 10, 0, 3, 0)]
    // GDM chat (captured 2026-12-14): details are null, reasoning_tokens is top-level and already in completion_tokens.
    [InlineData("""{"prompt_tokens":14,"total_tokens":26,"completion_tokens":12,"prompt_tokens_details":null,"reasoning_tokens":0,"completion_tokens_details":null}""", 14, 0, 12, 0)]
    public void Usage_parser_reads_each_provider_format(string json, long input, long cached, long output, long cacheWrite)
    {
        UsageParser.TryRead(JsonNode.Parse(json), out var usage).ShouldBeTrue();
        usage.ShouldBe(new TokenUsage(input, cached, output, CacheWriteInputTokens: cacheWrite));
    }

    [Theory]
    [InlineData("""{"prompt_tokens":100,"completion_tokens":50,"completion_tokens_details":{"reasoning_tokens":30}}""")]
    [InlineData("""{"prompt_tokens":100,"completion_tokens":50,"completion_tokens_details":null,"reasoning_tokens":30}""")]
    [InlineData("""{"input_tokens":100,"output_tokens":50,"output_tokens_details":{"reasoning_tokens":30}}""")]
    [InlineData("""{"input_tokens":100,"output_tokens":50,"output_tokens_details":{"thinking_tokens":30}}""")]
    [InlineData("""{"input_tokens":100,"output_tokens":50,"cache_read_input_tokens":0,"cache_creation_input_tokens":0,"output_tokens_details":{"thinking_tokens":30}}""")]
    public void Usage_parser_reads_reasoning_tokens_without_changing_the_cost(string json)
    {
        UsageParser.TryRead(JsonNode.Parse(json), out var usage).ShouldBeTrue();
        usage.ShouldBe(new TokenUsage(100, 0, 50, ReasoningTokens: 30));
        var price = new ModelPrice { InputPerMillionUsd = 1, OutputPerMillionUsd = 2 };
        CostCalculator.Calculate(usage, price).ShouldBe(CostCalculator.Calculate(new TokenUsage(100, 0, 50), price));

        var acc = new UsageAccumulator();
        UsageParser.Apply(acc, usage);
        acc.ToTokenUsage(0).ShouldBe(usage);
    }

    /// <summary>Google and xAI have what the model used to reason in the total only; it is charged as output.</summary>
    [Theory]
    [InlineData("""{"prompt_tokens":663,"completion_tokens":50,"total_tokens":837,"completion_tokens_details":{"reasoning_tokens":124}}""", 663, 174, 124)]
    [InlineData("""{"prompt_tokens":10,"completion_tokens":5,"total_tokens":75}""", 10, 65, 60)]
    [InlineData("""{"prompt_tokens":10,"completion_tokens":65,"total_tokens":75,"completion_tokens_details":{"reasoning_tokens":60}}""", 10, 65, 60)]
    [InlineData("""{"prompt_tokens":10,"completion_tokens":5,"total_tokens":0}""", 10, 5, 0)]
    [InlineData("""{"prompt_tokens":10,"total_tokens":10}""", 10, 0, 0)]
    public void Reasoning_that_only_the_total_has_is_output(string json, long input, long output, long reasoning)
    {
        UsageParser.TryRead(JsonNode.Parse(json), out var usage).ShouldBeTrue();
        usage.ShouldBe(new TokenUsage(input, 0, output, ReasoningTokens: reasoning));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Anthropic_streams_report_cache_writes_and_thinking(bool passthrough)
    {
        SseEvent[] events =
        [
            new("message_start", """{"type":"message_start","message":{"id":"m","model":"c","usage":{"input_tokens":10,"cache_read_input_tokens":5,"cache_creation_input_tokens":2,"output_tokens":1}}}"""),
            new("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":40,"output_tokens_details":{"thinking_tokens":25}}}"""),
        ];
        var acc = new UsageAccumulator();
        var translator = new AnthropicStreamTranslator(acc, includeUsage: false, created: 1);
        foreach (var evt in events)
        {
            _ = (passthrough ? AnthropicAdapter.Passthrough(evt, acc) : translator.Translate(evt))?.ToList();
        }

        acc.ToTokenUsage(0).ShouldBe(new TokenUsage(17, 5, 40, CacheWriteInputTokens: 2, ReasoningTokens: 25));
    }

    [Fact]
    public void Fast_stream_translation_matches_the_general_path()
    {
        string[] events =
        [
            """{"type":"message_start","message":{"id":"msg_1","model":"claude-x","usage":{"input_tokens":10,"output_tokens":1}}}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"t1","name":"lookup","input":{}}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hej på dig, \"citat\" \\ och\nny rad 🙂 <b>&</b>"}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"plain ascii"}}""",
            """{"index":0,"delta":{"text":"fields in another order","type":"text_delta"},"type":"content_block_delta"}""",
            """{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"id\": 1, \"q\": \"å\""}}""",
            """{"type":"content_block_delta","index":7,"delta":{"type":"input_json_delta","partial_json":"{}"}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"hmm"}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":""" + "\"" + new string('x', 3000) + "\"" + """}}""",
        ];

        var fastUsage = new UsageAccumulator();
        var slowUsage = new UsageAccumulator();
        var fast = new AnthropicStreamTranslator(fastUsage, includeUsage: true, created: 1);
        var slow = new AnthropicStreamTranslator(slowUsage, includeUsage: true, created: 1);
        foreach (var data in events)
        {
            var name = JsonNode.Parse(data)!["type"]!.GetValue<string>();
            var viaFast = fast.Translate(new SseEvent(name, data)).Select(e => e.Data).ToList();
            var viaSlow = slow.Translate(new SseEvent(null, data)).Select(e => e.Data).ToList(); // no event name: the general path
            viaFast.ShouldBe(viaSlow, data);
        }

        fastUsage.OutputCharacters.ShouldBe(slowUsage.OutputCharacters);
        fastUsage.OutputCharacters.ShouldBeGreaterThan(3000);
        fast.Translate(new SseEvent("ping", """{"type":"ping"}""")).ShouldBeEmpty();
        fast.Translate(new SseEvent("content_block_delta", "not json")).ShouldBeEmpty();
    }

    [Fact]
    public void Translated_requests_get_cache_markers_on_tools_system_and_optionally_the_conversation()
    {
        var chat = JsonNode.Parse("""
            {"model":"m","messages":[{"role":"system","content":"Long instructions"},{"role":"user","content":"Hej"},
             {"role":"assistant","content":"Hej!"},{"role":"user","content":"Vad kostar det?"}],
             "tools":[{"type":"function","function":{"name":"a","parameters":{"type":"object"}}},{"type":"function","function":{"name":"b","parameters":{"type":"object"}}}]}
            """)!.AsObject();

        var off = AnthropicRequestTranslator.Translate(chat, "claude");
        off.ToJsonString().ShouldNotContain("cache_control");
        off["system"]!.GetValue<string>().ShouldBe("Long instructions");

        var stat = AnthropicRequestTranslator.Translate(chat, "claude", PromptCacheMode.Static);
        stat["tools"]![1]!["cache_control"]!["type"]!.GetValue<string>().ShouldBe("ephemeral");
        stat["tools"]![0]!["cache_control"].ShouldBeNull();
        stat["system"]![0]!["text"]!.GetValue<string>().ShouldBe("Long instructions");
        stat["system"]![0]!["cache_control"].ShouldNotBeNull();
        stat["messages"]!.ToJsonString().ShouldNotContain("cache_control");

        var conversation = AnthropicRequestTranslator.Translate(chat, "claude", PromptCacheMode.Conversation);
        var messages = conversation["messages"]!.AsArray();
        var lastContent = messages[^1]!["content"]!.AsArray();
        lastContent[^1]!["cache_control"].ShouldNotBeNull();
        messages[0]!["content"]![0]!["cache_control"].ShouldBeNull();
        conversation.ToJsonString().Split("cache_control").Length.ShouldBe(4); // three markers; at most four are allowed

        // Without tools or a system prompt there is nothing static to mark.
        var bare = JsonNode.Parse("""{"model":"m","messages":[{"role":"user","content":"Hej"}]}""")!.AsObject();
        AnthropicRequestTranslator.Translate(bare, "claude", PromptCacheMode.Static).ToJsonString().ShouldNotContain("cache_control");
    }

    [Fact]
    public void Usage_parser_reads_speech_usage_by_duration_and_by_tokens()
    {
        UsageParser.TryRead(JsonNode.Parse("""{"type":"duration","seconds":12.5}"""), out var duration).ShouldBeTrue();
        duration.ShouldBe(new TokenUsage(0, 0, 0, 12.5m));

        UsageParser.TryRead(JsonNode.Parse("""{"type":"tokens","input_tokens":1000,"output_tokens":50,"input_token_details":{"audio_tokens":1000}}"""), out var tokens).ShouldBeTrue();
        tokens.ShouldBe(new TokenUsage(1000, 0, 50, AudioInputTokens: 1000));
    }

    [Theory]
    [InlineData("""{"prompt_tokens":100,"completion_tokens":40,"prompt_tokens_details":{"audio_tokens":60},"completion_tokens_details":{"audio_tokens":30}}""")]
    [InlineData("""{"input_tokens":100,"output_tokens":40,"input_token_details":{"audio_tokens":60},"output_token_details":{"audio_tokens":30}}""")]
    [InlineData("""{"input_tokens":100,"output_tokens":40,"input_tokens_details":{"audio_tokens":60},"output_tokens_details":{"audio_tokens":30}}""")]
    public void Usage_parser_reads_the_audio_part_of_the_tokens(string json)
    {
        UsageParser.TryRead(JsonNode.Parse(json), out var usage).ShouldBeTrue();
        usage.ShouldBe(new TokenUsage(100, 0, 40, AudioInputTokens: 60, AudioOutputTokens: 30));
    }

    [Theory]
    [InlineData("""{"text":"Hej","usage":{"type":"duration","seconds":7}}""", 0, 7, true)]
    [InlineData("""{"task":"transcribe","language":"swedish","duration":8.25,"text":"Hej","segments":[]}""", 0, 8.25, true)]
    [InlineData("""{"text":"Hej","usage":{"type":"tokens","input_tokens":100,"output_tokens":5}}""", 100, 0, true)]
    [InlineData("""{"text":"Hej"}""", 0, 0, false)]
    public void Transcription_usage_comes_from_usage_or_verbose_duration(string json, long input, double seconds, bool reported)
    {
        var (usage, wasReported) = ProviderJson.ReadTranscriptionUsage(Encoding.UTF8.GetBytes(json));
        wasReported.ShouldBe(reported);
        usage.InputTokens.ShouldBe(input);
        usage.AudioSeconds.ShouldBe((decimal)seconds);
    }

    [Theory]
    [InlineData("""{"created":1,"data":[{"url":"https://x/a.png"},{"b64_json":"AAAA"}]}""", 0, 0, 2)]
    [InlineData("""{"created":1,"data":[{"b64_json":"AAAA"}],"usage":{"input_tokens":500,"output_tokens":1000,"input_tokens_details":{"text_tokens":100,"image_tokens":400}}}""", 500, 1000, 1)]
    [InlineData("""{"usage":{"input_tokens":7,"output_tokens":9},"data":[]}""", 7, 9, 0)] // the usage may come first
    [InlineData("""{"created":1}""", 0, 0, 0)]
    public void Image_usage_counts_pictures_and_reads_reported_tokens(string json, long input, long output, int images) =>
        ProviderJson.ReadImageUsage(Encoding.UTF8.GetBytes(json)).ShouldBe(new TokenUsage(input, 0, output, Images: images));

    [Theory]
    [InlineData("""{"data":[{},{}]}""", """{"n":4,"size":"1024x1024"}""", 2.097152)] // two returned, four asked for
    [InlineData("""{"size":"512x512","data":[{}]}""", """{"n":1,"size":"auto"}""", 0.262144)] // the answer's size wins
    [InlineData("""{"data":[]}""", """{"n":2}""", 0)]
    public void Image_megapixels_follow_the_pictures_returned(string json, string request, decimal megapixels) =>
        ProviderJson.ReadImageUsage(Encoding.UTF8.GetBytes(json), (JsonObject)JsonNode.Parse(request)!).Megapixels.ShouldBe(megapixels);

    [Theory]
    [InlineData("""{"data":[{"b64_json":"AAAA"}""")]
    [InlineData("")]
    public void Image_usage_refuses_invalid_json(string json) =>
        Should.Throw<System.Text.Json.JsonException>(() => ProviderJson.ReadImageUsage(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Stream_usage_falls_back_to_the_estimated_audio_length()
    {
        var acc = new UsageAccumulator();
        acc.ToTokenUsage(17, 1.5m).AudioSeconds.ShouldBe(1.5m);
        UsageParser.Apply(acc, new TokenUsage(1000, 0, 50));
        acc.ToTokenUsage(17, 1.5m).ShouldBe(new TokenUsage(1000, 0, 50, 1.5m));
        UsageParser.Apply(acc, new TokenUsage(0, 0, 0, 9m));
        acc.ToTokenUsage(17, 1.5m).AudioSeconds.ShouldBe(9m);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void Usage_parser_does_not_invent_usage(string json)
    {
        UsageParser.TryRead(JsonNode.Parse(json), out var usage).ShouldBeFalse();
        usage.ShouldBe(default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Anthropic_stream_maps_text_tool_deltas_finish_and_usage(bool includeUsage)
    {
        var usage = new UsageAccumulator();
        var translator = new AnthropicStreamTranslator(usage, includeUsage, 42);
        var events = new[]
        {
            """{"type":"message_start","message":{"id":"m1","model":"claude","usage":{"input_tokens":10,"cache_read_input_tokens":5,"output_tokens":0}}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Answer"}}""",
            """{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"t1","name":"lookup"}}""",
            """{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"id\":1}"}}""",
            """{"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":8}}""",
            """{"type":"message_stop"}""",
        };
        var result = events.SelectMany(e => translator.Translate(new SseEvent(null, e))).ToArray();
        result[^1].Data.ShouldBe(SseEvent.Done);
        var chunks = result[..^1].Select(e => JsonNode.Parse(e.Data)!).ToArray();
        chunks[0]["choices"]![0]!["delta"]!["role"]!.GetValue<string>().ShouldBe("assistant");
        chunks[1]["choices"]![0]!["delta"]!["content"]!.GetValue<string>().ShouldBe("Answer");
        chunks[2]["choices"]![0]!["delta"]!["tool_calls"]![0]!["index"]!.GetValue<int>().ShouldBe(0);
        chunks[3]["choices"]![0]!["delta"]!["tool_calls"]![0]!["function"]!["arguments"]!.GetValue<string>().ShouldBe("""{"id":1}""");
        chunks.Any(c => c["usage"] is not null).ShouldBe(includeUsage);
        usage.ToTokenUsage(99).ShouldBe(new TokenUsage(15, 5, 8));
    }

    [Theory]
    [InlineData("""{"input_tokens":null,"cache_read_input_tokens":null,"cache_creation_input_tokens":null,"output_tokens":40}""", 66, 50, 4, 40, 9)]
    [InlineData("""{"output_tokens":40,"output_tokens_details":null}""", 66, 50, 4, 40, 9)]
    [InlineData("""{"input_tokens":0,"cache_read_input_tokens":0,"output_tokens":40}""", 66, 50, 4, 40, 9)] // some compatible servers
    [InlineData("""{"input_tokens":30,"cache_read_input_tokens":120,"cache_creation_input_tokens":10,"output_tokens":85,"output_tokens_details":{"thinking_tokens":60}}""", 160, 120, 10, 85, 60)]
    [InlineData("""{"cache_read_input_tokens":120}""", 136, 120, 4, 1, 9)]
    [InlineData("null", 66, 50, 4, 1, 9)]
    public void Anthropic_message_delta_has_the_counts_so_far_and_keeps_those_it_does_not_mention(string delta, long input, long cached, long written, long output, long reasoning)
    {
        var usage = new UsageAccumulator();
        AnthropicAdapter.Passthrough(new SseEvent("message_start",
            """{"type":"message_start","message":{"usage":{"input_tokens":12,"cache_read_input_tokens":50,"cache_creation_input_tokens":4,"output_tokens":1,"output_tokens_details":{"thinking_tokens":9}}}}"""), usage);

        AnthropicAdapter.Passthrough(new SseEvent("message_delta", $$$"""{"type":"message_delta","usage":{{{delta}}}}"""), usage);

        usage.ToTokenUsage(0).ShouldBe(new TokenUsage(input, cached, output, CacheWriteInputTokens: written, ReasoningTokens: reasoning));
    }

    [Fact]
    public async Task Sse_reader_handles_comments_crlf_multiline_and_final_event()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(": heartbeat\r\nevent: delta\r\ndata: first\r\ndata: second\r\n\r\nid: 2\ndata: [DONE]"));
        var events = new List<SseEvent>();
        await foreach (var evt in SseReader.ReadAsync(stream, TestContext.Current.CancellationToken))
        {
            events.Add(evt.Detached());
        }
        events.ShouldBe([new SseEvent("delta", "first\nsecond"), new SseEvent(null, "[DONE]")]);
        events[0].Format().ShouldBe("event: delta\ndata: first\ndata: second\n\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // in many data lines
    public async Task Sse_reader_gives_up_an_event_that_does_not_end(bool lines)
    {
        await using var stream = new EndlessEvent(lines);

        const int limit = 1024 * 1024;
        await Should.ThrowAsync<EventTooLargeException>(async () =>
        {
            await foreach (var evt in SseReader.ReadAsync(stream, TestContext.Current.CancellationToken, maxEventBytes: limit)) { evt.IsDone.ShouldBeFalse(); }
        });

        stream.Sent.ShouldBeInRange(limit, 2L * limit);
    }

    /// <summary>A stream whose first event goes on for 64 MB.</summary>
    private sealed class EndlessEvent(bool lines) : Stream
    {
        private static readonly byte[] Line = Encoding.UTF8.GetBytes("data: " + new string('a', 1017) + "\n");

        public long Sent { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Sent >= 1L << 26) { return 0; } // so that a missing limit fails the test instead of the machine
            var chunk = Line.AsSpan(0, Math.Min(count, Line.Length));
            if (lines && chunk.Length < Line.Length) { chunk = Line.AsSpan(1, 1); }
            if (lines || Sent == 0) { chunk[..^1].CopyTo(buffer.AsSpan(offset)); buffer[offset + chunk.Length - 1] = lines ? (byte)'\n' : (byte)'a'; }
            else { buffer.AsSpan(offset, chunk.Length).Fill((byte)'a'); }
            Sent += chunk.Length;
            return chunk.Length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Sse_reader_preserves_empty_data_lines()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("data:\ndata: next\n\ndata:\n\n"));
        var events = new List<SseEvent>();
        await foreach (var evt in SseReader.ReadAsync(stream, TestContext.Current.CancellationToken))
        {
            events.Add(evt.Detached());
        }
        events.ShouldBe([new SseEvent(null, "\nnext"), new SseEvent(null, "")]);
    }
}

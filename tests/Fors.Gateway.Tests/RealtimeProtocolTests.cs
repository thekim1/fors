using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Usage;
using Fors.Gateway.Realtime;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;
using Fors.Domain.Pii;

namespace Fors.Gateway.Tests;

public sealed class RealtimeProtocolTests
{
    [Theory]
    [InlineData("""{"type":"input_audio_buffer.append","audio":"AAAAAAAA"}""", RealtimeClientEvent.AudioAppend, 6)]
    [InlineData("""{"audio":"AAAAAA==","event_id":"e1","type":"session.input_audio_buffer.append"}""", RealtimeClientEvent.AudioAppend, 4)]
    [InlineData("""{"type":"input_audio_buffer.append","audio":"AAA+AA=="}""", RealtimeClientEvent.AudioAppend, 4)]
    [InlineData("""{"type":"session.update","session":{"model":"x"}}""", RealtimeClientEvent.SessionUpdate, 0)]
    [InlineData("""{"type":"transcription_session.update","session":{}}""", RealtimeClientEvent.SessionUpdate, 0)]
    [InlineData("""{"type":"conversation.item.create","audio":"AAAA"}""", RealtimeClientEvent.ConversationItemCreate, 0)]
    [InlineData("""{"type":"response.create"}""", RealtimeClientEvent.ResponseCreate, 0)]
    [InlineData("""{"type":"input_audio_buffer.commit"}""", RealtimeClientEvent.Other, 0)]
    [InlineData("""{"type":"input_audio_buffer.append","audio":""", RealtimeClientEvent.Other, 0)]
    [InlineData("""[1,2]""", RealtimeClientEvent.Other, 0)]
    public void Client_events_are_classified_and_audio_measured_without_decoding(string json, RealtimeClientEvent kind, long audioBytes)
    {
        var (actualKind, actualAudio) = RealtimeEvents.InspectClient(Encoding.UTF8.GetBytes(json));
        actualKind.ShouldBe(kind);
        actualAudio.ShouldBe(audioBytes);
    }

    [Theory]
    [InlineData("""{"type":"response.output_audio.delta","delta":"AAAA"}""", RealtimeServerEvent.AudioDelta)]
    [InlineData("""{"event_id":"e","type":"response.audio.delta","delta":"AAAA"}""", RealtimeServerEvent.AudioDelta)]
    [InlineData("""{"type":"session.output_audio.delta","delta":"AAAA"}""", RealtimeServerEvent.AudioDelta)]
    [InlineData("""{"type":"session.updated","session":{}}""", RealtimeServerEvent.SessionState)]
    [InlineData("""{"type":"conversation.item.input_audio_transcription.completed","usage":{}}""", RealtimeServerEvent.InputTranscriptionCompleted)]
    [InlineData("""{"type":"response.done"}""", RealtimeServerEvent.Other)]
    [InlineData("""not json""", RealtimeServerEvent.Other)]
    public void Server_events_are_classified(string json, RealtimeServerEvent kind) =>
        RealtimeEvents.InspectServer(Encoding.UTF8.GetBytes(json)).ShouldBe(kind);

    [Theory]
    [InlineData("""{"audio":{"input":{"format":{"type":"audio/pcm","rate":24000}}}}""", 48_000)]
    [InlineData("""{"audio":{"input":{"format":{"type":"audio/pcm","rate":16000}}}}""", 32_000)]
    [InlineData("""{"audio":{"input":{"format":{"type":"audio/pcmu"}}}}""", 8_000)]
    [InlineData("""{"input_audio_format":"pcm16"}""", 48_000)]
    [InlineData("""{"input_audio_format":"g711_alaw"}""", 8_000)]
    [InlineData("""{"instructions":"x"}""", null)]
    public void The_input_format_gives_the_audio_rate(string session, int? bytesPerSecond) =>
        RealtimeEvents.InputBytesPerSecond(JsonNode.Parse(session) as JsonObject).ShouldBe(bytesPerSecond);

    [Fact]
    public void Usage_is_read_from_response_done_and_from_transcription_events()
    {
        RealtimeEvents.TryReadUsage((JsonObject)JsonNode.Parse("""
            {"type":"response.done","response":{"usage":{"input_tokens":120,"output_tokens":30,
             "input_token_details":{"cached_tokens":10,"text_tokens":20,"audio_tokens":100},"output_token_details":{"text_tokens":10,"audio_tokens":20}}}}
            """)!, out var conversation).ShouldBeTrue();
        conversation.ShouldBe(new TokenUsage(120, 10, 30, AudioInputTokens: 100, AudioOutputTokens: 20));

        RealtimeEvents.TryReadUsage((JsonObject)JsonNode.Parse("""{"type":"conversation.item.input_audio_transcription.completed","usage":{"type":"duration","seconds":2.5}}""")!, out var duration).ShouldBeTrue();
        duration.AudioSeconds.ShouldBe(2.5m);
    }

    [Fact]
    public void The_meter_prefers_reported_duration_and_keeps_input_transcription_apart()
    {
        var meter = new RealtimeMeter();
        meter.AddAudio(48_000);
        meter.SetInputBytesPerSecond(8_000);
        meter.AddAudio(8_000);
        meter.Snapshot().Session.AudioSeconds.ShouldBe(2m); // 1 s of PCM16 at 24 kHz, then 1 s of G.711

        var (whisper, large) = (new ModelDeployment { Name = "p/whisper", UpstreamModel = "whisper" }, new ModelDeployment { Name = "p/large", UpstreamModel = "large" });
        meter.Add(new TokenUsage(100, 0, 10));
        meter.Add(new TokenUsage(0, 0, 0, 1.5m), whisper);
        meter.Add(new TokenUsage(0, 0, 0, 2m), large);
        meter.Add(new TokenUsage(0, 0, 0, 1m), whisper);
        var (session, transcriptions) = meter.Snapshot();
        session.ShouldBe(new TokenUsage(100, 0, 10, 2m));
        transcriptions.Select(t => (t.Key, t.Value.AudioSeconds)).ShouldBe([(whisper, 2.5m), (large, 2m)]);

        meter.Add(new TokenUsage(0, 0, 0, 5m));
        meter.Snapshot().Session.AudioSeconds.ShouldBe(5m); // the provider's own count wins
    }

    [Fact]
    public void Conversation_items_count_their_audio_and_session_models_are_the_gateways()
    {
        var session = new ModelDeployment { Name = "p/realtime", UpstreamModel = "gpt-realtime", Kind = ModelKind.Realtime };
        var policy = new RealtimeEventPolicy(session, _ => null, PiiPolicy.Off, onPrem: false);

        var item = (JsonObject)JsonNode.Parse("""{"type":"conversation.item.create","item":{"content":[{"type":"input_audio","audio":"AAAAAAAA"}]}}""")!;
        policy.Apply(item, RealtimeClientEvent.ConversationItemCreate).AudioBytes.ShouldBe(6);

        var update = (JsonObject)JsonNode.Parse("""{"type":"session.update","session":{"model":"gpt-4o-realtime-preview"}}""")!;
        policy.Apply(update, RealtimeClientEvent.SessionUpdate).Rejection.ShouldBeNull();
        update["session"]!["model"]!.GetValue<string>().ShouldBe("gpt-realtime");

        var unknown = (JsonObject)JsonNode.Parse("""{"type":"session.update","session":{"audio":{"input":{"transcription":{"model":"whisper-1"}}}}}""")!;
        policy.Apply(unknown, RealtimeClientEvent.SessionUpdate).Rejection!.Code.ShouldBe("model_not_allowed");
    }

    [Fact]
    public void Mcp_tools_in_a_live_session_need_the_keys_permission()
    {
        var session = new ModelDeployment { Name = "p/realtime", UpstreamModel = "gpt-realtime", Kind = ModelKind.Realtime };
        const string mcp = """{"type":"session.update","session":{"tools":[{"type":"function","name":"f"},{"type":"mcp","server_url":"https://mcp.example"}]}}""";
        const string function = """{"type":"response.create","response":{"tools":[{"type":"function","name":"f"}]}}""";

        var strict = new RealtimeEventPolicy(session, _ => null, PiiPolicy.Off, onPrem: false);
        strict.Apply((JsonObject)JsonNode.Parse(mcp)!, RealtimeClientEvent.SessionUpdate).Rejection!.Code.ShouldBe("tool_not_allowed");
        strict.Apply((JsonObject)JsonNode.Parse(function)!, RealtimeClientEvent.ResponseCreate).Rejection.ShouldBeNull();

        var allowed = new RealtimeEventPolicy(session, _ => null, PiiPolicy.Off, onPrem: false, allowProviderTools: true);
        allowed.Apply((JsonObject)JsonNode.Parse(mcp)!, RealtimeClientEvent.SessionUpdate).Rejection.ShouldBeNull();
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", "", "wss://api.openai.com/v1/realtime?model=gpt-realtime")]
    [InlineData("https://res.openai.azure.com/openai/v1", "", "wss://res.openai.azure.com/openai/v1/realtime?model=gpt-realtime")]
    [InlineData("https://res.services.ai.azure.com/voice-live?api-version=2026-04-10", "", "wss://res.services.ai.azure.com/voice-live/realtime?api-version=2026-04-10&model=gpt-realtime")]
    [InlineData("http://vllm.local:8000/v1", "", "ws://vllm.local:8000/v1/realtime?model=gpt-realtime")]
    [InlineData("https://api.openai.com/v1", "intent=transcription", "wss://api.openai.com/v1/realtime?intent=transcription")]
    [InlineData("https://res.example/x?api-version=1", "api-version=2&api-key=secret&model=other&language=sv", "wss://res.example/x/realtime?api-version=1&language=sv&model=gpt-realtime")]
    public void The_upstream_session_url_is_the_base_url_plus_realtime(string baseUrl, string clientQuery, string expected)
    {
        var query = clientQuery.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).Select(p => KeyValuePair.Create(p[0], p[1])).ToList();
        RealtimeConnector.BuildUri(baseUrl, GatewayEndpoint.Realtime, "gpt-realtime", query).ShouldBe(new Uri(expected));
    }

    [Theory]
    [InlineData(ProviderType.Anthropic)]
    [InlineData(ProviderType.AmazonBedrock)]
    [InlineData(ProviderType.VertexAI)]
    [InlineData(ProviderType.Gemini)]
    public async Task Providers_without_OpenAIs_protocol_are_not_connected_to(ProviderType type)
    {
        using var http = new ProviderHttpClient(new ProviderAddressPolicy(new ProviderAddressOptions(), isProduction: false));
        var call = new RealtimeCall(new ProviderAccount { Name = "p", Type = type, BaseUrl = "https://provider.example" }, new ModelDeployment { Name = "m", UpstreamModel = "m" }, GatewayEndpoint.Realtime, "key", [], []);
        (await new RealtimeConnector(http).ConnectAsync(call, TestContext.Current.CancellationToken)).ShouldBe((null, ProviderFailure.EndpointNotSupported));
    }

    [Fact]
    public void Translations_have_their_own_path() =>
        RealtimeConnector.BuildUri("https://api.openai.com/v1", GatewayEndpoint.RealtimeTranslations, "gpt-realtime-translate", [])
            .ShouldBe(new Uri("wss://api.openai.com/v1/realtime/translations?model=gpt-realtime-translate"));

    [Fact]
    public void Gdm_live_transcription_uses_the_providers_realtime_path() =>
        RealtimeConnector.BuildUri("https://ai.gdm.se/api/v1", GatewayEndpoint.RealtimeGdm, "pianissimo-sv-live", [])
            .ShouldBe(new Uri("wss://ai.gdm.se/api/v1/realtime?model=pianissimo-sv-live"));

    [Fact]
    public void Http_paths_keep_a_query_string_on_the_base_url() =>
        ProviderTransport.BuildUri("https://res.openai.azure.com/openai?api-version=2025-04-01-preview", "chat/completions")
            .ShouldBe(new Uri("https://res.openai.azure.com/openai/chat/completions?api-version=2025-04-01-preview"));

    [Fact]
    public void Gdm_transcription_done_is_read_as_audio_duration()
    {
        const string done = """{"type":"transcription.done","text":"Hej","audio_seconds":4.93}""";
        RealtimeEvents.InspectServer(Encoding.UTF8.GetBytes(done)).ShouldBe(RealtimeServerEvent.TranscriptionDone);
        RealtimeEvents.TryReadUsage((JsonObject)JsonNode.Parse(done)!, out var usage).ShouldBeTrue();
        usage.AudioSeconds.ShouldBe(4.93m);

        var meter = new RealtimeMeter(32_000);
        meter.AddAudio(32_000); // one second of 16 kHz PCM16
        meter.Add(usage);
        meter.Snapshot().Session.AudioSeconds.ShouldBe(4.93m); // the provider's duration wins
    }

    [Fact]
    public void Live_text_goes_through_the_administrators_own_filters()
    {
        var session = new ModelDeployment { Name = "live", UpstreamModel = "live", Kind = ModelKind.Realtime };
        var filters = PiiFilterSet.Create([new("Kund", @"K\d{4}", "KUND"), new("Prov", @"P\d{4}", "PROV", PiiFilterMode.RecordOnly)], []);
        var policy = new RealtimeEventPolicy(session, _ => null, PiiPolicy.Block, onPrem: false, piiFilters: filters);
        static JsonObject Item(string text) => (JsonObject)JsonNode.Parse($$$"""{"type":"conversation.item.create","item":{"type":"message","role":"user","content":[{"type":"input_text","text":"{{{text}}}"}]}}""")!;

        policy.Apply(Item("P1234"), RealtimeClientEvent.ConversationItemCreate).Rejection.ShouldBeNull();
        policy.PiiApplied.ShouldBe(PiiPolicy.Allow);
        policy.Apply(Item("K1234"), RealtimeClientEvent.ConversationItemCreate).Rejection.ShouldNotBeNull();
        policy.Apply(Item("P1234"), RealtimeClientEvent.ConversationItemCreate).Rejection.ShouldBeNull();

        policy.PiiApplied.ShouldBe(PiiPolicy.Block);
        policy.PiiCategories.ShouldBe("Kund:1,Prov:2");
        policy.PiiHints.ShouldBe(PiiHints.None);

        policy.Apply(Item("090-16 10 00"), RealtimeClientEvent.ConversationItemCreate);
        policy.Apply(Item("info@umea.se"), RealtimeClientEvent.ConversationItemCreate);
        policy.PiiHints.ShouldBe(PiiHints.LandlineNumber | PiiHints.SharedMailbox);
    }

    [Fact]
    public void Gdm_session_updates_and_errors_use_the_top_level_shape()
    {
        var session = new ModelDeployment { Name = "gdm/live", UpstreamModel = "pianissimo-sv-live", Kind = ModelKind.Realtime };
        var policy = new RealtimeEventPolicy(session, _ => null, PiiPolicy.Off, onPrem: false);
        var update = (JsonObject)JsonNode.Parse("""{"type":"session.update","model":"pianissimo-sv-live"}""")!;

        policy.Apply(update, RealtimeClientEvent.SessionUpdate).Rejection.ShouldBeNull();
        update["model"]!.GetValue<string>().ShouldBe("pianissimo-sv-live");

        // A session object does not let a top-level model through: the session stays on the routed model.
        var sneaky = (JsonObject)JsonNode.Parse("""{"type":"session.update","session":{},"model":"other-model"}""")!;
        policy.Apply(sneaky, RealtimeClientEvent.SessionUpdate).Rejection.ShouldBeNull();
        sneaky["model"]!.GetValue<string>().ShouldBe("pianissimo-sv-live");

        var error = JsonNode.Parse(RealtimeEvents.VllmError(new GatewayError(404, "model_not_found", "The model does not exist.")))!;
        error["type"]!.GetValue<string>().ShouldBe("error");
        error["code"]!.GetValue<string>().ShouldBe("model_not_found");
        error["error"]!.GetValue<string>().ShouldBe("The model does not exist.");
    }
}

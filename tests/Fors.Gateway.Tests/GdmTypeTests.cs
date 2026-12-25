using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Requests;

namespace Fors.Gateway.Tests;

/// <summary>GDM's JSON task endpoints: SystemOne decisions and forecasts, billed from their reported token usage.</summary>
public sealed class GdmTypeTests(GatewayFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SystemOne_request_is_passed_through_and_charged_by_input_tokens()
    {
        var marker = "DECISION-" + Guid.NewGuid().ToString("N");
        var sent = new JsonObject
        {
            ["model"] = "eu/decision",
            ["state"] = "Kassan ligger nere. " + marker,
            ["questions"] = new JsonObject
            {
                ["outage"] = new JsonObject { ["type"] = "noul", ["instructions"] = "Är en tjänst nere?" },
            },
            ["test"] = marker,
        };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/systemone", sent.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        answer["answers"]!["outage"]!["noul"]!.GetValue<double>().ShouldBe(0.99);

        var upstream = JsonNode.Parse(await fixture.UpstreamBodyAsync("v1", marker))!;
        upstream["model"]!.GetValue<string>().ShouldBe("eu-decision");
        JsonNode.DeepEquals(upstream["state"], sent["state"]).ShouldBeTrue();
        JsonNode.DeepEquals(upstream["questions"], sent["questions"]).ShouldBeTrue();

        var usage = await fixture.UsageAsync(response);
        usage.Endpoint.ShouldBe(GatewayEndpoint.SystemOne);
        usage.InputTokens.ShouldBe(245);
        usage.OutputTokens.ShouldBe(0);
        usage.CostUsd.ShouldBe(0.000245m);
    }

    [Fact]
    public async Task Forecast_request_is_passed_through_and_charged_for_the_horizon()
    {
        var marker = "FORECAST-" + Guid.NewGuid().ToString("N");
        var sent = new JsonObject
        {
            ["model"] = "eu/forecast",
            ["series"] = new JsonArray(12.5, 13.1, 14.2),
            ["predictionLength"] = 24,
            ["test"] = marker,
        };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/forecast", sent.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["prediction_length"]!.GetValue<int>().ShouldBe(24);

        var upstream = JsonNode.Parse(await fixture.UpstreamBodyAsync("v1", marker))!;
        upstream["model"]!.GetValue<string>().ShouldBe("eu-forecast");
        JsonNode.DeepEquals(upstream["series"], sent["series"]).ShouldBeTrue();

        var usage = await fixture.UsageAsync(response);
        usage.Endpoint.ShouldBe(GatewayEndpoint.Forecast);
        usage.InputTokens.ShouldBe(11);
        usage.OutputTokens.ShouldBe(24);
        usage.CostUsd.ShouldBe(0.000059m); // 11 input tokens at $1 and 24 output tokens at $2 per million
    }

    [Fact]
    public async Task Document_conversion_forwards_the_multipart_form_and_charges_by_page()
    {
        var key = await fixture.CreateKeyAsync();
        using var form = new MultipartFormDataContent
        {
            { new StringContent("docs/document"), "model" },
            { new StringContent("standard"), "quality" },
            { new StringContent("md"), "to_formats" },
            { new StringContent("md"), "to_formats" },
        };
        var file = new ByteArrayContent("%PDF-1.7 test"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "files", "rapport.pdf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents/convert") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);

        using var response = await fixture.Client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        body["document"]!["md_content"]!.GetValue<string>().ShouldBe("# Rapport");
        body["usage"]!["pages"]!.GetValue<int>().ShouldBe(12);

        var usage = await fixture.UsageAsync(response);
        usage.Endpoint.ShouldBe(GatewayEndpoint.DocumentConversion);
        usage.Pages.ShouldBe(12);
        usage.CostUsd.ShouldBe(0.012m); // 12 pages at $0.001
    }

    [Fact]
    public async Task Document_conversion_without_a_page_count_is_charged_by_the_page_estimate()
    {
        using var response = await ConvertAsync("docsnousage/document", "NOUSAGE-" + Guid.NewGuid().ToString("N"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var usage = await fixture.UsageAsync(response);
        usage.Pages.ShouldBe(100); // Gateway:DocumentPageEstimate
        usage.CostUsd.ShouldBe(0.1m); // 100 pages at $0.001
    }

    [Theory]
    [InlineData(null, "advanced")]
    [InlineData(null, " Advanced ")]
    [InlineData(null, "standard", "advanced")] // a form can hold a field twice, and the provider chooses which one counts
    [InlineData(null, "advanced", "standard")]
    [InlineData("advanced", "advanced")] // the client asked for it itself, whatever the policy adds
    public async Task Gdm_advanced_document_conversion_is_refused_on_standard_docling(string? forced, params string[] quality)
    {
        using var response = await ConvertAsync("gdmdocs/docling", "ADVSTD-" + Guid.NewGuid().ToString("N"), forced is null ? null : new RequestPolicy { Overrides = Quality(forced) }, quality);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("docling-advanced");
        (await fixture.UsageAsync(response)).Outcome.ShouldBe(RequestOutcome.Rejected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("standard")]
    public async Task Gdm_docling_advanced_is_always_sent_with_quality_advanced(string? quality)
    {
        var marker = "ADV-" + Guid.NewGuid().ToString("N");
        using var response = await ConvertAsync("gdmdocs/docling-advanced", marker, policy: null, quality is null ? [] : [quality]);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var sent = await fixture.UpstreamBodyAsync("gdmdocs", marker);
        sent.ShouldContain("name=quality");
        sent.ShouldContain("advanced");
        sent.ShouldNotContain("standard");
        var usage = await fixture.UsageAsync(response);
        usage.Pages.ShouldBe(2);
        usage.CostUsd.ShouldBe(0.02m); // 2 pages at the advanced $0.01
    }

    /// <summary>GDM bills advanced conversion as another model. Plain docling does not have it, whoever asks, so the price is right.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_a_policy_asks_for_is_left_out_for_standard_docling(bool forced)
    {
        var marker = "POLSTD-" + Guid.NewGuid().ToString("N");
        using var response = await ConvertAsync("gdmdocs/docling", marker, forced ? new RequestPolicy { Overrides = Quality("advanced") } : new RequestPolicy { Defaults = Quality("advanced") });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.UpstreamBodyAsync("gdmdocs", marker)).ShouldNotContain("name=quality");
        Ignored(response).ShouldBe("quality");
        (await fixture.UsageAsync(response)).CostUsd.ShouldBe(0.002m); // 2 pages at the standard $0.001
    }

    [Fact]
    public async Task What_a_policy_asks_for_goes_to_the_model_that_has_it()
    {
        var marker = "POLADV-" + Guid.NewGuid().ToString("N");
        using var response = await ConvertAsync("gdmdocs/docling-advanced", marker, new RequestPolicy { Overrides = Quality("advanced") });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.UpstreamBodyAsync("gdmdocs", marker)).ShouldContain("advanced");
        Ignored(response).ShouldBeNull();
        (await fixture.UsageAsync(response)).CostUsd.ShouldBe(0.02m);
    }

    [Fact]
    public async Task A_policy_can_hold_every_conversion_to_standard()
    {
        var marker = "FORCESTD-" + Guid.NewGuid().ToString("N");
        using var response = await ConvertAsync("gdmdocs/docling", marker, new RequestPolicy { Overrides = Quality("standard") }, "advanced");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var sent = await fixture.UpstreamBodyAsync("gdmdocs", marker);
        sent.ShouldContain("standard");
        sent.ShouldNotContain("advanced");
        Ignored(response).ShouldBeNull();
        (await fixture.UsageAsync(response)).CostUsd.ShouldBe(0.002m);
    }

    /// <summary>A server that is not GDM's has its own idea of quality, so it gets the policy's value although GDM's docling did not.</summary>
    [Fact]
    public async Task What_was_left_out_for_docling_goes_to_the_next_target()
    {
        var alias = await fixture.CreateRouteAsync("gdmdocsfail/docling", "docs/document");
        var marker = "POLNEXT-" + Guid.NewGuid().ToString("N");
        using var response = await ConvertAsync(alias, marker, new RequestPolicy { Defaults = Quality("advanced") });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.UpstreamBodyAsync("gdmdocsfail", marker)).ShouldNotContain("name=quality");
        (await fixture.UpstreamBodyAsync("docs", marker)).ShouldContain("advanced");
        Ignored(response).ShouldBeNull();
    }

    private static Dictionary<string, JsonElement> Quality(string value) => new() { ["quality"] = JsonSerializer.SerializeToElement(value) };

    private static string? Ignored(HttpResponseMessage response) => response.Headers.TryGetValues("x-fors-ignored", out var names) ? names.Single() : null;

    private async Task<HttpResponseMessage> ConvertAsync(string model, string marker, RequestPolicy? policy = null, params string[] quality)
    {
        var key = await fixture.CreateKeyAsync(k => k.RequestPolicy = policy);
        using var form = new MultipartFormDataContent { { new StringContent(model), "model" } };
        foreach (var value in quality)
        {
            form.Add(new StringContent(value), "quality");
        }

        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.7 " + marker));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "files", "rapport.pdf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents/convert") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        return await fixture.Client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Speech_is_passed_through_as_audio_and_charged_by_its_reported_duration()
    {
        var marker = "SPEECH-" + Guid.NewGuid().ToString("N");
        var sent = new JsonObject
        {
            ["model"] = "tts/tts",
            ["input"] = "Hej, detta är ett test. " + marker,
            ["voice"] = "axel",
            ["language"] = "swedish",
        };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/audio/speech", sent.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("audio/wav");
        response.Headers.GetValues("X-Audio-Duration-Seconds").Single().ShouldBe("4.93");
        response.Headers.GetValues("X-Audio-Original-Duration-Seconds").Single().ShouldBe("5.50");
        response.Headers.GetValues("X-Audio-Trimmed-Seconds").Single().ShouldBe("0.57");
        var audio = await response.Content.ReadAsByteArrayAsync(Ct);
        audio.ShouldBe(GatewayFixture.Wav(4.93));

        var usage = await fixture.UsageAsync(response);
        usage.Endpoint.ShouldBe(GatewayEndpoint.AudioSpeech);
        usage.AudioSeconds.ShouldBe(4.93m);
        usage.CostUsd.ShouldBe(0.000493m); // 4.93 seconds at $0.006 per minute
    }

    [Fact]
    public async Task Image_generation_is_charged_by_requested_megapixels()
    {
        var sent = new JsonObject
        {
            ["model"] = "imgmp/image",
            ["prompt"] = "En röd stuga",
            ["size"] = "1024x1024",
            ["n"] = 2,
        };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/images/generations", sent.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var usage = await fixture.UsageAsync(response);
        usage.Endpoint.ShouldBe(GatewayEndpoint.ImageGenerations);
        usage.Megapixels.ShouldBe(2.097152m); // two 1024×1024 pictures
        usage.CostUsd.ShouldBe(0.083886m); // 2.097152 MP at $0.04 per megapixel, stored to six decimals
    }

    [Fact]
    public async Task Image_megapixels_are_charged_for_the_pictures_returned_at_the_answered_size()
    {
        var sent = new JsonObject { ["model"] = "imgmpone/image", ["prompt"] = "En röd stuga", ["size"] = "1024x1024", ["n"] = 4 };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/images/generations", sent.ToJsonString());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var usage = await fixture.UsageAsync(response);
        usage.Megapixels.ShouldBe(0.262144m); // one 512×512 picture, not four 1024×1024
        usage.CostUsd.ShouldBe(0.010486m);
    }

    [Fact]
    public async Task Gdm_realtime_transcription_is_relayed_and_billed_by_the_reported_audio_seconds()
    {
        var key = await fixture.CreateKeyAsync();
        var alias = await fixture.CreateRouteAsync("gdm/live");
        using var socket = await fixture.ConnectRealtimeAsync(key, alias, "/v1/realtime/gdm");

        (await ReceiveAsync(socket))["type"]!.GetValue<string>().ShouldBe("session.created");
        await SendAsync(socket, new JsonObject { ["type"] = "session.update", ["model"] = "pianissimo-sv-live" });
        // 32,000 bytes = one second of GDM's 16 kHz mono PCM16.
        await SendAsync(socket, new JsonObject { ["type"] = "input_audio_buffer.append", ["audio"] = Convert.ToBase64String(new byte[32_000]) });
        await SendAsync(socket, new JsonObject { ["type"] = "input_audio_buffer.commit", ["final"] = true });

        var delta = await ReceiveAsync(socket);
        delta["type"]!.GetValue<string>().ShouldBe("transcription.delta");
        delta["delta"]!.GetValue<string>().ShouldBe("Hej från Umeå");
        var done = await ReceiveAsync(socket);
        done["type"]!.GetValue<string>().ShouldBe("transcription.done");
        done["audio_seconds"]!.GetValue<decimal>().ShouldBe(1m);
        (await ReceiveCloseAsync(socket)).ShouldBe(WebSocketCloseStatus.NormalClosure);

        var upstream = fixture.Realtime.Last("gdm");
        upstream.Path.ShouldBe("/gdm/v1/realtime");
        upstream.Query.ShouldBe("?model=gdm-live");
        upstream.Authorization.ShouldBe("Bearer " + fixture.ProviderSecret);
        upstream.Received.ShouldContain(e => e["type"]!.GetValue<string>() == "session.update" && e["model"]!.GetValue<string>() == "gdm-live");

        var usage = await fixture.UsageForKeyAsync(key.Id);
        usage.Endpoint.ShouldBe(GatewayEndpoint.RealtimeGdm);
        usage.AudioSeconds.ShouldBe(1m);
        usage.CostUsd.ShouldBe(0.0001m); // 1 s at $0.006 per minute
    }

    [Fact]
    public async Task Task_kinds_do_not_mix_with_chat_or_each_other()
    {
        var key = await fixture.CreateKeyAsync();
        using (var decision = await fixture.SendRawAsync(key, "/v1/systemone",
            new JsonObject { ["model"] = "eu/forecast", ["state"] = "x", ["questions"] = new JsonObject() }.ToJsonString()))
        {
            decision.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var chat = await fixture.SendRawAsync(key, "/v1/chat/completions",
            new JsonObject { ["model"] = "eu/decision", ["messages"] = new JsonArray() }.ToJsonString()))
        {
            chat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }

    private static Task SendAsync(WebSocket socket, JsonObject evt) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(evt), WebSocketMessageType.Text, true, Ct);

    private static async Task<JsonObject> ReceiveAsync(WebSocket socket)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var buffer = new byte[64 * 1024];
        var length = 0;
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), cts.Token);
            length += result.Count;
        }
        while (!result.EndOfMessage);

        result.MessageType.ShouldBe(WebSocketMessageType.Text);
        return (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, length))!;
    }

    private static async Task<WebSocketCloseStatus?> ReceiveCloseAsync(WebSocket socket)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (socket.State == WebSocketState.CloseReceived)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cts.Token);
                }

                return result.CloseStatus;
            }
        }
    }
}
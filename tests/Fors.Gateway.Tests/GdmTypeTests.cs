using System.Net;
using System.Text.Json.Nodes;
using Fors.Domain;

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
}
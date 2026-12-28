using System.Buffers;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Usage;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Tests;

/// <summary>The one place where a request's usage is estimated (<see cref="RequestEstimates"/>), per kind of endpoint.</summary>
public class RequestEstimatesTests
{
    private static readonly GatewayOptions Options = new() { DocumentPageEstimate = 12, DefaultOutputTokenEstimate = 500 };

    private static (TokenUsage Sent, TokenUsage Expected, long Context) Estimate(GatewayEndpoint endpoint, string json, UploadedFiles? upload = null)
    {
        var info = GatewayEndpoints.Info(endpoint);
        var body = JsonNode.Parse(json)!.AsObject();
        using var request = new RequestBody(body, json.Length, upload);
        var sent = RequestEstimates.Sent(info, request, default, Options);
        return (sent, RequestEstimates.Expected(info, sent, body, Options), RequestEstimates.ContextTokens(info, sent, body));
    }

    [Fact]
    public void Text_is_estimated_from_its_size_and_the_output_tokens_asked_for()
    {
        const string json = """{"model":"m","messages":[{"role":"user","content":"hello there"}],"max_tokens":40}""";
        var input = CostCalculator.EstimateInputTokens(json.Length, default);

        Estimate(GatewayEndpoint.ChatCompletions, json).ShouldBe((new TokenUsage(input, 0, 0), new TokenUsage(input, 0, 40), input));
        Estimate(GatewayEndpoint.ChatCompletions, """{"model":"m"}""").Expected.OutputTokens.ShouldBe(500);
        Estimate(GatewayEndpoint.Embeddings, """{"model":"m","input":"x"}""").Expected.OutputTokens.ShouldBe(0);
    }

    [Fact]
    public void A_free_endpoint_is_estimated_at_nothing_whatever_a_policy_adds()
    {
        var info = GatewayEndpoints.Info(GatewayEndpoint.AnthropicCountTokens);

        Estimate(GatewayEndpoint.AnthropicCountTokens, """{"model":"m","messages":[]}""").ShouldBe((default, default, 0));
        RequestEstimates.WithPolicyPrompt(default, info, promptCharacters: 4000).ShouldBe(default);
        RequestEstimates.WithPolicyPrompt(new TokenUsage(10, 0, 0), GatewayEndpoints.Info(GatewayEndpoint.ChatCompletions), 4000)
            .ShouldBe(new TokenUsage(10 + CostCalculator.EstimateTokens(4000), 0, 0));
    }

    [Fact]
    public void Pictures_are_counted_and_measured_both_when_sent_and_for_the_budget()
    {
        var (sent, expected, context) = Estimate(GatewayEndpoint.ImageGenerations, """{"model":"m","prompt":"a cat","n":2,"size":"1000x1000"}""");

        (sent.Images, sent.Megapixels, sent.OutputTokens).ShouldBe((2, 2m, 0L));
        (expected.Images, expected.Megapixels, expected.OutputTokens).ShouldBe((2, 2m, 2L * CostCalculator.ImageOutputTokensEstimate));
        context.ShouldBe(0);
    }

    [Fact]
    public void Audio_is_estimated_from_its_playing_time()
    {
        var pooled = ArrayPool<byte>.Shared.Rent(64_000);
        var audio = new UploadedFiles(AttachmentKinds.Audio, [new UploadedFile("file", pooled.AsMemory(0, 64_000), "a.bin", null)], pooled);
        var transcription = CostCalculator.EstimateTranscription(AudioDuration.Estimate(audio.Files[0].Data.Span));
        var (sent, expected, context) = Estimate(GatewayEndpoint.AudioTranscriptions, """{"model":"m"}""", audio);

        sent.ShouldBe(new TokenUsage(transcription.InputTokens, 0, 0, transcription.AudioSeconds));
        expected.ShouldBe(transcription);
        context.ShouldBe(0);
    }

    [Fact]
    public void Speech_pages_and_forecast_steps_have_their_own_estimate()
    {
        var speech = Estimate(GatewayEndpoint.AudioSpeech, """{"model":"m","input":"Read this sentence aloud, please."}""");
        speech.Sent.AudioSeconds.ShouldBeGreaterThan(0);
        speech.Expected.AudioSeconds.ShouldBeGreaterThanOrEqualTo(speech.Sent.AudioSeconds);
        speech.Expected.InputTokens.ShouldBe(0);

        var pages = Estimate(GatewayEndpoint.DocumentConversion, """{"model":"m"}""");
        pages.Sent.Pages.ShouldBe(12);
        pages.Expected.ShouldBe(new TokenUsage(0, 0, 0, Pages: 12));

        Estimate(GatewayEndpoint.Forecast, """{"model":"m","predictionLength":24}""").Expected.OutputTokens.ShouldBe(24);
        Estimate(GatewayEndpoint.Forecast, """{"model":"m","predictionLength":99999}""").Expected.OutputTokens.ShouldBe(1024);
        Estimate(GatewayEndpoint.Forecast, """{"model":"m"}""").Expected.OutputTokens.ShouldBe(500);
    }

    [Fact]
    public void Only_endpoints_that_say_so_charge_an_answer_without_usage()
    {
        var sent = new TokenUsage(30, 0, 0);
        var reported = new TokenUsage(7, 0, 0);
        var document = new TokenUsage(30, 0, 0, Pages: 12);

        RequestEstimates.OrUnreported(default, GatewayEndpoints.Info(GatewayEndpoint.Rerank), sent).ShouldBe(sent);
        RequestEstimates.OrUnreported(default, GatewayEndpoints.Info(GatewayEndpoint.Embeddings), sent).ShouldBe(sent);
        RequestEstimates.OrUnreported(reported, GatewayEndpoints.Info(GatewayEndpoint.Rerank), sent).ShouldBe(reported);
        RequestEstimates.OrUnreported(default, GatewayEndpoints.Info(GatewayEndpoint.DocumentConversion), document).ShouldBe(new TokenUsage(0, 0, 0, Pages: 12));
        RequestEstimates.OrUnreported(default, GatewayEndpoints.Info(GatewayEndpoint.ChatCompletions), sent).ShouldBe(default);
    }

    [Fact]
    public void The_context_window_limits_the_longest_input_of_an_embeddings_batch()
    {
        var (sent, _, context) = Estimate(GatewayEndpoint.Embeddings, """{"model":"m","input":["short","a somewhat longer input than the first one"]}""");

        context.ShouldBeGreaterThan(0);
        context.ShouldBeLessThan(sent.InputTokens);
    }
}

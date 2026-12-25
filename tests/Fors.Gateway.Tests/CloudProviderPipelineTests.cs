using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>
/// Amazon Bedrock, Vertex AI and the Gemini API behind the whole gateway: keys, routing, fallback, data residency, usage and
/// cost, with the clouds' answers faked at their real addresses.
/// </summary>
public sealed class CloudProviderPipelineTests(GatewayFixture fixture)
{
    private const string Stockholm = "https://bedrock-runtime.eu-north-1.amazonaws.com";
    private const string VertexEu = "https://aiplatform.eu.rep.googleapis.com/v1/projects/p/locations/eu";
    private const string GeminiApi = "https://generativelanguage.googleapis.com/v1beta/openai";
    private const string AccessKey = "AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The clouds of one test, with the names clients call their models by.</summary>
    private sealed record Clouds(ProviderAccount Bedrock, ProviderAccount Vertex, ProviderAccount Gemini)
    {
        public string Model(ProviderAccount provider, string upstream) => provider.Deployments.Single(d => d.UpstreamModel == upstream).Name;
    }

    private async Task<Clouds> AddCloudsAsync()
    {
        var id = Guid.NewGuid().ToString("N")[..10];
        await using var scope = fixture.Services.CreateAsyncScope();
        var protector = scope.ServiceProvider.GetRequiredService<CredentialProtector>();
        var clouds = new Clouds(
            Provider("bedrock", ProviderType.AmazonBedrock, Stockholm, ProviderAuthMode.AwsAccessKey, AccessKey, DataResidency.Eu,
                Model("eu.anthropic.claude-opus-5-5"), Model("eu.amazon.nova-pro-v1:0"), Model("amazon.titan-embed-text-v2:0", ModelKind.Embedding), Model("global.anthropic.claude-opus-5-5", residency: DataResidency.External)),
            Provider("vertex", ProviderType.VertexAI, VertexEu, ProviderAuthMode.GoogleServiceAccount, TestGoogleKey.Create(), DataResidency.Eu, Model("gemini-3.5-flash"), Model("claude-opus-5-5")),
            Provider("gemini", ProviderType.Gemini, GeminiApi, ProviderAuthMode.Bearer, "gemini-key", DataResidency.External, Model("gemini-3.5-flash")));
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.ProviderAccounts.AddRange(clouds.Bedrock, clouds.Vertex, clouds.Gemini);
        await db.SaveChangesAsync(Ct);
        return clouds;

        ProviderAccount Provider(string name, ProviderType type, string baseUrl, ProviderAuthMode authMode, string credential, DataResidency residency, params ModelDeployment[] models)
        {
            foreach (var model in models)
            {
                model.Name = $"{name}-{id}/{model.UpstreamModel}";
            }

            return new ProviderAccount
            {
                Name = $"{name}-{id}", Type = type, BaseUrl = baseUrl, AuthMode = authMode, EncryptedCredential = protector.Protect(credential), Residency = residency,
                TimeoutSeconds = 10, CreatedAt = DateTimeOffset.UtcNow, Deployments = [.. models],
            };
        }

        static ModelDeployment Model(string upstream, ModelKind kind = ModelKind.Chat, DataResidency? residency = null) => new()
        {
            Name = upstream, UpstreamModel = upstream, Kind = kind, Residency = residency,
            Prices = [new ModelPrice { InputPerMillionUsd = 1, OutputPerMillionUsd = 2, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1) }],
        };
    }

    private async Task<string> AddRouteAsync(params Guid[] models)
    {
        var route = new RouteAlias { Name = "cloud/" + Guid.NewGuid(), Kind = ModelKind.Chat, Targets = [.. models.Select((m, i) => new RouteTarget { ModelDeploymentId = m, Priority = i })] };
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.RouteAliases.Add(route);
        await db.SaveChangesAsync(Ct);
        return route.Name;
    }

    private WebApplicationFactory<Program> Gateway(FakeProvider clouds) => fixture.Derive(services =>
    {
        services.RemoveAll<ProviderHttpClient>();
        services.AddSingleton(clouds.Http);
    });

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Events(params byte[][] messages)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([.. messages.SelectMany(m => m)]) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.amazon.eventstream");
        return response;
    }

    private const string ClaudeAnswer = """
        {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5","content":[{"type":"text","text":"Hej från Claude"}],"stop_reason":"end_turn","usage":{"input_tokens":100,"output_tokens":20}}
        """;

    private const string GeminiAnswer = """
        {"id":"g1","object":"chat.completion","model":"gemini-3.5-flash","choices":[{"index":0,"message":{"role":"assistant","content":"Hej från Gemini"},"finish_reason":"stop"}],
         "usage":{"prompt_tokens":100,"completion_tokens":20,"total_tokens":150}}
        """;

    /// <summary>What each cloud answers when nothing is wrong.</summary>
    private static HttpResponseMessage Answer(FakeProvider.Sent sent) => (sent.Address.Host, sent.Address.AbsolutePath) switch
    {
        (_, var path) when path.EndsWith("claude-opus-5-5/invoke", StringComparison.Ordinal) || path.EndsWith("claude-opus-5-5:rawPredict", StringComparison.Ordinal) => Json(ClaudeAnswer),
        (_, var path) when path.EndsWith("/converse", StringComparison.Ordinal) => Json(
            """{"output":{"message":{"role":"assistant","content":[{"text":"Hej från Nova"}]}},"stopReason":"end_turn","usage":{"inputTokens":100,"outputTokens":20,"totalTokens":120}}"""),
        (_, var path) when path.EndsWith("/converse-stream", StringComparison.Ordinal) => Events(
            AwsTests.Message("messageStart", """{"role":"assistant"}"""),
            AwsTests.Message("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"Hej "}}"""),
            AwsTests.Message("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"från Nova"}}"""),
            AwsTests.Message("contentBlockStop", """{"contentBlockIndex":0}"""),
            AwsTests.Message("messageStop", """{"stopReason":"end_turn"}"""),
            AwsTests.Message("metadata", """{"usage":{"inputTokens":100,"outputTokens":20,"totalTokens":120},"metrics":{"latencyMs":5}}""")),
        (_, var path) when path.Contains("titan-embed", StringComparison.Ordinal) => Json("""{"embedding":[0.5,-0.5],"inputTextTokenCount":7}"""),
        (_, var path) when path.EndsWith("/chat/completions", StringComparison.Ordinal) => Json(GeminiAnswer),
        _ => Json("""{"error":{"message":"unexpected"}}""", HttpStatusCode.NotFound),
    };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, TestKey key, string endpoint, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
        return await client.SendAsync(request, Ct);
    }

    private static JsonObject Chat(string model, bool stream = false) => new()
    {
        ["model"] = model, ["max_tokens"] = 50, ["stream"] = stream, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Hej" }),
    };

    private async Task<UsageRecord> UsageAsync(WebApplicationFactory<Program> gateway, HttpResponseMessage response)
    {
        await gateway.Services.GetRequiredService<UsageWriter>().FlushAsync(Ct);
        return await fixture.UsageAsync(response);
    }

    private static string Header(HttpResponseMessage response, string name) => response.Headers.GetValues(name).Single();

    [Fact]
    public async Task Every_cloud_answers_in_the_clients_format_and_is_paid_for()
    {
        var clouds = await AddCloudsAsync();
        using var fake = new FakeProvider { Answer = Answer };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        var key = await fixture.CreateKeyAsync();

        (ProviderAccount Provider, string Upstream, string Text, int Output)[] calls =
        [
            (clouds.Bedrock, "eu.anthropic.claude-opus-5-5", "Hej från Claude", 20),
            (clouds.Bedrock, "eu.amazon.nova-pro-v1:0", "Hej från Nova", 20),
            (clouds.Vertex, "claude-opus-5-5", "Hej från Claude", 20),
            (clouds.Vertex, "gemini-3.5-flash", "Hej från Gemini", 50), // 30 tokens of thinking are only in Google's total
            (clouds.Gemini, "gemini-3.5-flash", "Hej från Gemini", 50),
        ];
        foreach (var (provider, upstream, text, output) in calls)
        {
            using var response = await SendAsync(client, key, "/v1/chat/completions", Chat(clouds.Model(provider, upstream)));
            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
            response.StatusCode.ShouldBe(HttpStatusCode.OK, upstream);
            body["choices"]![0]!["message"]!["content"]!.GetValue<string>().ShouldBe(text);
            Header(response, "x-fors-provider").ShouldBe(provider.Name);
            Header(response, "x-fors-residency").ShouldBe(provider.Residency.ToString());

            var usage = await UsageAsync(gateway, response);
            (usage.ProviderAccountId, usage.InputTokens, usage.OutputTokens, usage.CostUsd).ShouldBe((provider.Id, 100, output, (100m + (2 * output)) / 1_000_000));
        }

        // Each at its own address, with its own way to authenticate.
        fake.Requests.Select(r => r.Address.AbsoluteUri).ShouldBe(
        [
            $"{Stockholm}/model/eu.anthropic.claude-opus-5-5/invoke",
            $"{Stockholm}/model/eu.amazon.nova-pro-v1%3A0/converse",
            $"{VertexEu}/publishers/anthropic/models/claude-opus-5-5:rawPredict",
            $"{VertexEu}/endpoints/openapi/chat/completions",
            $"{GeminiApi}/chat/completions",
        ]);
        fake.Requests.Take(2).ShouldAllBe(r => r.Headers["Authorization"].StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal));
        fake.Requests.Skip(2).Select(r => r.Headers["Authorization"]).ShouldBe(["Bearer google-token", "Bearer google-token", "Bearer gemini-key"]);
        fake.TokenRequests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Claude_in_the_clouds_speaks_the_Messages_API_and_Titan_makes_embeddings()
    {
        var clouds = await AddCloudsAsync();
        using var fake = new FakeProvider { Answer = Answer };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        var key = await fixture.CreateKeyAsync();

        foreach (var model in new[] { clouds.Model(clouds.Bedrock, "eu.anthropic.claude-opus-5-5"), clouds.Model(clouds.Vertex, "claude-opus-5-5") })
        {
            using var message = await SendAsync(client, key, "/v1/messages", Chat(model));
            message.StatusCode.ShouldBe(HttpStatusCode.OK);
            JsonNode.Parse(await message.Content.ReadAsStringAsync(Ct))!["content"]![0]!["text"]!.GetValue<string>().ShouldBe("Hej från Claude");
        }

        // Nova has no such API, wherever it runs.
        using (var nova = await SendAsync(client, key, "/v1/messages", Chat(clouds.Model(clouds.Bedrock, "eu.amazon.nova-pro-v1:0"))))
        {
            nova.IsSuccessStatusCode.ShouldBeFalse();
        }

        var titan = clouds.Model(clouds.Bedrock, "amazon.titan-embed-text-v2:0");
        using var embedding = await SendAsync(client, key, "/v1/embeddings", new JsonObject { ["model"] = titan, ["input"] = new JsonArray("ett", "två") });
        embedding.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = JsonNode.Parse(await embedding.Content.ReadAsStringAsync(Ct))!;
        body["data"]!.AsArray().Select(d => d!["index"]!.GetValue<int>()).ShouldBe([0, 1]);
        (await UsageAsync(gateway, embedding)).InputTokens.ShouldBe(14); // Titan takes one text at a time
    }

    [Fact]
    public async Task A_stream_from_Bedrock_reaches_the_client_as_server_sent_events()
    {
        var clouds = await AddCloudsAsync();
        using var fake = new FakeProvider { Answer = Answer };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();

        using var response = await SendAsync(client, await fixture.CreateKeyAsync(), "/v1/chat/completions", Chat(clouds.Model(clouds.Bedrock, "eu.amazon.nova-pro-v1:0"), stream: true));

        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).Select(l => l[6..]).ToList();
        lines[^1].ShouldBe("[DONE]");
        string.Concat(lines.SkipLast(1).Select(l => JsonNode.Parse(l)!["choices"]?.AsArray().FirstOrDefault()?["delta"]?["content"]?.GetValue<string>())).ShouldBe("Hej från Nova");
        var usage = await UsageAsync(gateway, response);
        (usage.InputTokens, usage.OutputTokens, usage.Outcome).ShouldBe((100, 20, RequestOutcome.Success));
    }

    [Fact]
    public async Task A_route_moves_on_when_one_cloud_throttles_and_the_next_one_does_not_know_a_setting()
    {
        var clouds = await AddCloudsAsync();
        var route = await AddRouteAsync(
            clouds.Bedrock.Deployments.Single(d => d.UpstreamModel == "eu.anthropic.claude-opus-5-5").Id, clouds.Gemini.Deployments.Single().Id, clouds.Vertex.Deployments.Single(d => d.UpstreamModel == "gemini-3.5-flash").Id);
        using var fake = new FakeProvider
        {
            Answer = sent => sent.Address.Host.StartsWith("bedrock", StringComparison.Ordinal)
                ? Json("""{"message":"Too many requests, please wait before trying again."}""", HttpStatusCode.TooManyRequests) : Answer(sent),
        };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        var body = Chat(route);
        body["frequency_penalty"] = 0.5; // Claude has none and the Gemini API refuses it; Gemini on Vertex AI takes it
        body["user"] = "anna";

        using var response = await SendAsync(client, await fixture.CreateKeyAsync(), "/v1/chat/completions", body);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Header(response, "x-fors-provider").ShouldBe(clouds.Vertex.Name);
        // The third provider got the request as the client wrote it, without what the first two needed.
        var sent = fake.Requests[^1].Json;
        (sent["frequency_penalty"]!.GetValue<double>(), sent["model"]!.GetValue<string>(), sent["max_tokens"]!.GetValue<int>()).ShouldBe((0.5, "google/gemini-3.5-flash", 50));
        sent["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("Hej");
    }

    [Fact]
    public async Task A_key_that_must_stay_in_the_EU_does_not_reach_a_global_model_or_the_Gemini_API()
    {
        var clouds = await AddCloudsAsync();
        using var fake = new FakeProvider { Answer = Answer };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        var key = await fixture.CreateKeyAsync(k => k.AllowedResidencies = [DataResidency.Eu]);

        foreach (var model in new[] { clouds.Model(clouds.Bedrock, "global.anthropic.claude-opus-5-5"), clouds.Model(clouds.Gemini, "gemini-3.5-flash") })
        {
            using var refused = await SendAsync(client, key, "/v1/chat/completions", Chat(model));
            refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, model); // no_eligible_provider: the key's own limit is not told apart
        }

        fake.Requests.ShouldBeEmpty();
        using var allowed = await SendAsync(client, key, "/v1/chat/completions", Chat(clouds.Model(clouds.Bedrock, "eu.anthropic.claude-opus-5-5")));
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_service_account_Google_refuses_pauses_the_provider_and_the_route_goes_on_without_it()
    {
        var clouds = await AddCloudsAsync();
        var route = await AddRouteAsync(clouds.Vertex.Deployments.Single(d => d.UpstreamModel == "gemini-3.5-flash").Id, clouds.Gemini.Deployments.Single().Id);
        using var fake = new FakeProvider { Answer = Answer, TokenAnswer = () => Json("""{"error":"invalid_grant","error_description":"Invalid JWT Signature."}""", HttpStatusCode.BadRequest) };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        var key = await fixture.CreateKeyAsync();

        for (var i = 0; i < 3; i++)
        {
            using var response = await SendAsync(client, key, "/v1/chat/completions", Chat(route));
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            Header(response, "x-fors-provider").ShouldBe(clouds.Gemini.Name);
        }

        fake.TokenRequests.Count.ShouldBe(1); // the pause spares the requests after the first
        var open = await gateway.Services.GetRequiredService<ICircuitBreakerStore>().GetOpenAsync([clouds.Vertex.Id], Ct);
        open.ShouldContainKeyAndValue(clouds.Vertex.Id, CircuitReason.CredentialRejected);
    }

    [Fact]
    public async Task The_model_list_says_where_each_model_runs()
    {
        var clouds = await AddCloudsAsync();
        using var fake = new FakeProvider { Answer = Answer };
        await using var gateway = Gateway(fake);
        using var client = gateway.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await fixture.CreateKeyAsync()).Secret);
        using var response = await client.SendAsync(request, Ct);
        var models = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray().ToDictionary(m => m!["id"]!.GetValue<string>(), m => m!);

        foreach (var provider in new[] { clouds.Bedrock, clouds.Vertex, clouds.Gemini })
        {
            foreach (var model in provider.Deployments)
            {
                models[model.Name].ToJsonString().ShouldContain((model.Residency ?? provider.Residency).ToString(), Case.Insensitive, model.Name);
            }
        }
    }
}

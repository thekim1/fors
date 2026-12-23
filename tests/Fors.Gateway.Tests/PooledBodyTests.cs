using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Fors.Domain;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>
/// Request bodies are read from and written to pooled buffers. A buffer returned too early would show one client's prompt to
/// another provider call, so what goes upstream is compared with what the client sent.
/// </summary>
public sealed class PooledBodyTests(GatewayFixture fixture)
{
    private const string Swedish = "Överklagande från Åsa: \"rad 1\"\nrad 2 <b>&amp;</b> 'x' \\ \u2028 😀 ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Content_is_the_same_json_with_text_as_utf8()
    {
        // Larger than the first buffer, so it grows on the way.
        var body = new JsonObject { ["model"] = "m", ["n"] = 1, ["none"] = null, ["text"] = string.Concat(Enumerable.Repeat(Swedish, 500)) };
        using var content = new PooledJsonContent(body);
        var bytes = await content.ReadAsByteArrayAsync(Ct);

        JsonNode.DeepEquals(JsonNode.Parse(bytes), body).ShouldBeTrue();
        content.Headers.ContentLength.ShouldBe(bytes.Length);
        content.Headers.ContentType!.ToString().ShouldBe("application/json");
        var text = Encoding.UTF8.GetString(bytes);
        text.ShouldContain("Överklagande från Åsa");
        text.ShouldNotContain("\\u00");
    }

    [Fact]
    public async Task A_buffer_is_not_reused_while_it_is_still_being_written()
    {
        var body = new JsonObject { ["text"] = new string('a', 100_000) };
        var content = new PooledJsonContent(body);
        using var provider = new HeldStream();
        var write = content.CopyToAsync(provider, Ct);
        await provider.Started.Task.WaitAsync(Ct);

        // HttpClient is done with the request (the provider answered early) while the write is under way.
        content.Dispose();
        Overwrite();
        provider.Continue.SetResult();
        await write;

        Encoding.UTF8.GetString(provider.Received!).ShouldBe(body.ToJsonString());
        await Should.ThrowAsync<ObjectDisposedException>(() => content.CopyToAsync(new MemoryStream(), Ct));

        // Rents what the pool would hand to the next requests, in every size the buffer can have, and writes in it.
        static void Overwrite()
        {
            var rented = Enumerable.Range(12, 10).SelectMany(bits => Enumerable.Range(0, 4).Select(_ => ArrayPool<byte>.Shared.Rent(1 << bits))).ToList();
            rented.ForEach(b => b.AsSpan().Fill((byte)'X'));
            rented.ForEach(b => ArrayPool<byte>.Shared.Return(b));
        }
    }

    [Fact]
    public void A_released_body_throws_instead_of_showing_another_request()
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1024);
        var length = Encoding.UTF8.GetBytes("""{"messages":[{"content":"secret"}]}""", buffer);
        var document = JsonDocument.Parse(buffer.AsMemory(0, length));
        using var request = new RequestBody(JsonObject.Create(document.RootElement)!, length) { Json = new PooledJson(document, buffer) };
        request.Body["messages"]![0]!["content"]!.GetValue<string>().ShouldBe("secret");

        request.ReleaseJson();
        request.ReleaseJson(); // once is enough, twice is harmless
        Should.Throw<ObjectDisposedException>(() => request.Body.ToJsonString());
    }

    [Fact]
    public async Task Large_requests_at_the_same_time_each_arrive_whole()
    {
        var key = await fixture.CreateKeyAsync();
        var run = Guid.NewGuid().ToString("N");
        var prompts = Enumerable.Range(0, 48).ToDictionary(i => $"{run}-{i:00}", i => Prompt($"{run}-{i:00}", 50 + i * 40));
        await using var gateway = fixture.Derive(services => services.Configure<GatewayOptions>(o => o.MaxRequestBodyBytes = 1024 * 1024));
        using var client = gateway.CreateHttpsClient(allowAutoRedirect: true);
        await Parallel.ForEachAsync(prompts, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct }, async (p, ct) =>
        {
            var body = new JsonObject
            {
                ["model"] = "eu/ok", ["stream"] = p.Key[^1] % 2 == 0,
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = p.Value }),
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key.Secret) },
            };
            using var response = await client.SendAsync(request, ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            await response.Content.ReadAsStringAsync(ct);
        });

        var sent = await fixture.UpstreamRequestsAsync(e => Text(e.RequestMessage!.BodyAsBytes).Contains(run, StringComparison.Ordinal), prompts.Count);
        sent.Select(e => JsonNode.Parse(e.RequestMessage!.BodyAsBytes)!["messages"]![0]!["content"]!.GetValue<string>())
            .Order(StringComparer.Ordinal).ShouldBe(prompts.Values.Order(StringComparer.Ordinal));

        // The marker is repeated all through the prompt, so a piece of another request shows.
        static string Prompt(string marker, int times) => string.Concat(Enumerable.Repeat(marker + ' ' + Swedish, times));
    }

    /// <summary>The first model is a reasoning model, for which the gateway renames and removes parameters; the next one is not.</summary>
    [Fact]
    public async Task A_fallback_gets_what_the_client_sent_not_what_the_first_model_needed()
    {
        var reasoning = await fixture.AddDeploymentAsync("eu", "fail503", contextWindow: null, ParameterProfile.OpenAIReasoning);
        var route = await fixture.CreateRouteAsync(reasoning, "onprem/ok");
        var marker = Guid.NewGuid().ToString("N");
        var body = new JsonObject
        {
            ["model"] = route, ["max_tokens"] = 20, ["temperature"] = 0.3, ["logit_bias"] = new JsonObject { ["50256"] = -100 }, ["user"] = marker,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = Swedish }),
        };
        using var response = await fixture.SendRawAsync(await fixture.CreateKeyAsync(), "/v1/chat/completions", body.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("x-fors-fallbacks").Single().ShouldBe("1");

        var sent = (await fixture.UpstreamRequestsAsync(e => Text(e.RequestMessage!.BodyAsBytes).Contains(marker, StringComparison.Ordinal), 2))
            .Select(e => JsonNode.Parse(e.RequestMessage!.BodyAsBytes)!.AsObject()).ToDictionary(b => b["model"]!.GetValue<string>());
        var first = sent["eu-fail503"];
        first["max_completion_tokens"]!.GetValue<int>().ShouldBe(20);
        first.ContainsKey("max_tokens").ShouldBeFalse();
        first.ContainsKey("temperature").ShouldBeFalse();

        body["model"] = "onprem-ok";
        JsonNode.DeepEquals(sent["onprem-ok"], body).ShouldBeTrue(sent["onprem-ok"].ToJsonString());
    }

    private static string Text(byte[]? bytes) => bytes is null ? string.Empty : Encoding.UTF8.GetString(bytes);

    /// <summary>A connection that takes its time: it reads the buffer it was given only after <see cref="Continue"/>.</summary>
    private sealed class HeldStream : MemoryStream
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public byte[]? Received { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            await Continue.Task.WaitAsync(cancellationToken);
            Received = buffer.ToArray();
        }
    }
}

using System.IO.Pipelines;
using System.Text.Json.Nodes;
using BenchmarkDotNet.Attributes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Amazon;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.Google;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Benchmarks;

/// <summary>
/// The provider leg of a request: serialise the body, call upstream, read the answer (JSON or SSE) and write it to
/// the client. Upstream is an in-process stub, so the numbers are the gateway's CPU and allocation cost only.
/// </summary>
[MemoryDiagnoser]
public class ProviderBenchmarks
{
    private OpenAICompatibleAdapter _openai = null!;
    private OpenAICompatibleAdapter _openaiWire = null!;
    private AnthropicAdapter _anthropic = null!;
    private BedrockAdapter _bedrock = null!;
    private GoogleAdapter _google = null!;
    private ProviderAccount _openaiProvider = null!;
    private ProviderAccount _anthropicProvider = null!;
    private ProviderAccount _bedrockProvider = null!;
    private ProviderAccount _geminiProvider = null!;
    private JsonObject _chat = null!;
    private JsonObject _chatStream = null!;
    private JsonObject _embeddings = null!;

    [GlobalSetup]
    public void Setup()
    {
        var http = new ProviderHttpClient(new StubUpstream());
        _openai = new OpenAICompatibleAdapter(http);
        _openaiWire = new OpenAICompatibleAdapter(new ProviderHttpClient(new StubUpstream { ChatStream = Payloads.OpenAIWireStream() }));
        _anthropic = new AnthropicAdapter(http, TimeProvider.System);
        _openaiProvider = Provider(ProviderType.OpenAICompatible);
        _anthropicProvider = Provider(ProviderType.Anthropic);
        _bedrock = new BedrockAdapter(http, TimeProvider.System);
        _google = new GoogleAdapter(new ProviderHttpClient(new StubUpstream { ChatStream = Payloads.OpenAIWireStream() }), TimeProvider.System);
        _bedrockProvider = Provider(ProviderType.AmazonBedrock);
        _geminiProvider = Provider(ProviderType.Gemini);
        _chat = (JsonObject)JsonNode.Parse(Payloads.ChatRequest("bench-chat"))!;
        _chatStream = (JsonObject)JsonNode.Parse(Payloads.ChatRequest("bench-chat", stream: true))!;
        _embeddings = (JsonObject)JsonNode.Parse(Payloads.EmbeddingsRequest("bench-embed"))!;
    }

    [Benchmark(Description = "Chat JSON (OpenAI-compatible)")]
    public Task ChatJson() => SendAsync(_openai, _openaiProvider, GatewayEndpoint.ChatCompletions, _chat, stream: false);

    [Benchmark(Description = "Embeddings 16x1536 (OpenAI-compatible)")]
    public Task EmbeddingsJson() => SendAsync(_openai, _openaiProvider, GatewayEndpoint.Embeddings, _embeddings, stream: false);

    [Benchmark(Description = "Chat stream 300 chunks (OpenAI-compatible)")]
    public Task ChatStream() => SendAsync(_openai, _openaiProvider, GatewayEndpoint.ChatCompletions, _chatStream, stream: true);

    [Benchmark(Description = "Chat stream 300 chunks (OpenAI wire format: usage:null per chunk)")]
    public Task ChatStreamWire() => SendAsync(_openaiWire, _openaiProvider, GatewayEndpoint.ChatCompletions, _chatStream, stream: true);

    [Benchmark(Description = "Messages stream 300 chunks (Anthropic passthrough)")]
    public Task AnthropicPassthroughStream() => SendAsync(_anthropic, _anthropicProvider, GatewayEndpoint.AnthropicMessages, _chatStream, stream: true);

    [Benchmark(Description = "Chat stream 300 chunks (Anthropic translated)")]
    public Task AnthropicTranslatedStream() => SendAsync(_anthropic, _anthropicProvider, GatewayEndpoint.ChatCompletions, _chatStream, stream: true);

    [Benchmark(Description = "Chat JSON (Amazon Bedrock: Converse, signed)")]
    public Task BedrockJson() => SendAsync(_bedrock, _bedrockProvider, GatewayEndpoint.ChatCompletions, _chat, stream: false);

    [Benchmark(Description = "Chat stream 300 chunks (Amazon Bedrock: Converse, signed)")]
    public Task BedrockStream() => SendAsync(_bedrock, _bedrockProvider, GatewayEndpoint.ChatCompletions, _chatStream, stream: true);

    [Benchmark(Description = "Chat stream 300 chunks (Gemini API)")]
    public Task GeminiStream() => SendAsync(_google, _geminiProvider, GatewayEndpoint.ChatCompletions, _chatStream, stream: true);

    private static async Task SendAsync(IProviderAdapter adapter, ProviderAccount provider, GatewayEndpoint endpoint, JsonObject body, bool stream)
    {
        var call = new ProviderCall(provider, provider.Deployments[0], endpoint, body, stream, "MADEUPACCESSKEYID:made-up-secret-access-key", false, StreamIdleTimeout: TimeSpan.FromMinutes(10));
        var result = await adapter.SendAsync(call, CancellationToken.None);
        var client = PipeWriter.Create(Stream.Null);
        switch (result)
        {
            case ProviderJsonResult json:
                // Mirrors ProviderAttempts: the provider's bytes are written back to the client.
                using (json)
                {
                    await client.WriteAsync(json.Body);
                }

                break;
            case ProviderStreamResult events:
                using (events)
                {
                    // Mirrors ProviderAttempts.RelayStreamAsync: events that arrived together are flushed together.
                    await using var reader = events.Events.GetAsyncEnumerator();
                    var unflushed = 0;
                    while (true)
                    {
#pragma warning disable CA2012 // consumed once, as in RelayStreamAsync
                        var next = reader.MoveNextAsync();
#pragma warning restore CA2012
                        bool? more = next.IsCompletedSuccessfully ? next.Result : null;
                        if (unflushed > 0 && (more != true || unflushed >= 16 * 1024))
                        {
                            await client.FlushAsync();
                            unflushed = 0;
                        }

                        if (!(more ?? await next))
                        {
                            break;
                        }

                        reader.Current.WriteTo(client);
                        unflushed += reader.Current.Utf8.Length;
                    }
                }

                break;
            default:
                throw new InvalidOperationException("Unexpected provider result " + result.GetType().Name);
        }
    }

    private static ProviderAccount Provider(ProviderType type)
    {
        var provider = new ProviderAccount
        {
            Name = type.ToString(), Type = type, TimeoutSeconds = 60,
            BaseUrl = type == ProviderType.AmazonBedrock ? "https://bedrock-runtime.eu-north-1.amazonaws.com" : "http://upstream/v1",
            AuthMode = type switch
            {
                ProviderType.Anthropic => ProviderAuthMode.XApiKeyHeader,
                ProviderType.AmazonBedrock => ProviderAuthMode.AwsAccessKey,
                _ => ProviderAuthMode.Bearer,
            },
        };
        provider.Deployments.Add(new ModelDeployment { Name = "bench/chat", UpstreamModel = "bench-chat", ProviderAccount = provider });
        return provider;
    }
}

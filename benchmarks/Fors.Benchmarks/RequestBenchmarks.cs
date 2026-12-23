using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BenchmarkDotNet.Attributes;
using Fors.Domain;
using Fors.Domain.Pii;
using Fors.Domain.Requests;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Benchmarks;

/// <summary>Per-request work on the client's body before it is sent upstream: parse, PII scan, rewrite, serialise.</summary>
[MemoryDiagnoser]
public class RequestBenchmarks
{
    private byte[] _bytes = null!;
    private JsonObject _body = null!;

    [Params("small", "large")]
    public string Size { get; set; } = "small";

    [GlobalSetup]
    public void Setup()
    {
        _bytes = Encoding.UTF8.GetBytes(Size == "small" ? Payloads.ChatRequest("fors/chat") : Payloads.LargeChatRequest("fors/chat"));
        _body = (JsonObject)JsonNode.Parse(_bytes)!;
    }

    /// <summary>As <see cref="RequestBodyReader"/> does it: over the buffer the body was read into.</summary>
    [Benchmark(Description = "Parse body")]
    public JsonObject? Parse()
    {
        using var document = JsonDocument.Parse(_bytes.AsMemory(), GatewayRequestHandler.JsonOptions);
        return JsonObject.Create(document.RootElement);
    }

    [Benchmark(Description = "Rewrite + serialise (one attempt that may fall back)")]
    public long? PrepareAttempt()
    {
        var original = RequestRewriter.Save(_body);
        RequestRewriter.Apply(_body, GatewayEndpoint.ChatCompletions, "bench-chat", ParameterProfile.Standard, streaming: false);
        using var content = new PooledJsonContent(_body);
        original.Restore(_body);
        return content.Headers.ContentLength;
    }

    [Benchmark(Description = "PII scan (detect only)")]
    public bool PiiScan() => PiiJsonScanner.Scan(_body, redact: false).HasPii;
}

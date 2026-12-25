using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers.Amazon;

namespace Fors.Benchmarks;

/// <summary>Representative request and response bodies. Sizes are chosen to match typical municipal workloads.</summary>
public static class Payloads
{
    /// <summary>A short chat request (~0.5 KB): system prompt plus one user question.</summary>
    public static string ChatRequest(string model, bool stream = false) => new JsonObject
    {
        ["model"] = model,
        ["messages"] = new JsonArray(
            new JsonObject { ["role"] = "system", ["content"] = "Du är en hjälpsam assistent för Ålby kommun. Svara kort och sakligt på svenska." },
            new JsonObject { ["role"] = "user", ["content"] = "Vilka handlingar behöver jag skicka in för att ansöka om bygglov för ett uterum, och hur lång är handläggningstiden?" }),
        ["max_tokens"] = 400,
        ["temperature"] = 0.2,
        ["stream"] = stream,
    }.ToJsonString();

    /// <summary>A large RAG-style chat request (~64 KB) with retrieved document chunks and conversation history.</summary>
    public static string LargeChatRequest(string model, bool stream = false)
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = "Besvara frågor utifrån dokumenten nedan. Hänvisa till källan." });
        var paragraph = string.Concat(Enumerable.Repeat("Kommunfullmäktige beslutade att anta detaljplanen för området med de ändringar som framgår av samrådsredogörelsen. ", 8));
        for (var i = 0; messages.ToJsonString().Length < 64 * 1024; i++)
        {
            messages.Add(new JsonObject { ["role"] = i % 2 == 0 ? "user" : "assistant", ["content"] = $"Dokument {i}: {paragraph}" });
        }

        return new JsonObject { ["model"] = model, ["messages"] = messages, ["max_tokens"] = 1000, ["stream"] = stream }.ToJsonString();
    }

    public static string EmbeddingsRequest(string model, int inputs = 16) => new JsonObject
    {
        ["model"] = model,
        ["input"] = new JsonArray([.. Enumerable.Range(0, inputs).Select(i => (JsonNode?)$"Stycke {i} ur kommunens riktlinjer för ekonomiskt bistånd, uppdaterade efter beslut i socialnämnden.")]),
    }.ToJsonString();

    public static readonly byte[] ChatResponse = Encoding.UTF8.GetBytes("""
        {"id":"chatcmpl-bench","object":"chat.completion","created":1760000000,"model":"bench-chat","system_fingerprint":"fp_bench","choices":[{"index":0,"message":{"role":"assistant","content":"För bygglov för ett uterum behöver du skicka in en ansökan med situationsplan, fasadritningar, planritning och sektionsritning. Handläggningstiden är normalt upp till tio veckor från det att ansökan är komplett.","refusal":null},"logprobs":null,"finish_reason":"stop"}],"usage":{"prompt_tokens":96,"completion_tokens":58,"total_tokens":154,"prompt_tokens_details":{"cached_tokens":0,"audio_tokens":0},"completion_tokens_details":{"reasoning_tokens":0,"audio_tokens":0,"accepted_prediction_tokens":0,"rejected_prediction_tokens":0}}}
        """);

    /// <summary>OpenAI embeddings response: <paramref name="inputs"/> vectors of <paramref name="dimensions"/> floats (~300 KB for 16 × 1536).</summary>
    public static byte[] EmbeddingsResponse(int inputs = 16, int dimensions = 1536)
    {
        var random = new Random(42);
        var sb = new StringBuilder("{\"object\":\"list\",\"data\":[");
        for (var i = 0; i < inputs; i++)
        {
            sb.Append(i == 0 ? "" : ",").Append("{\"object\":\"embedding\",\"index\":").Append(i).Append(",\"embedding\":[");
            for (var d = 0; d < dimensions; d++)
            {
                sb.Append(d == 0 ? "" : ",").Append(((random.NextDouble() * 2) - 1).ToString("0.000000000", CultureInfo.InvariantCulture));
            }

            sb.Append("]}");
        }

        sb.Append("],\"model\":\"bench-embed\",\"usage\":{\"prompt_tokens\":512,\"total_tokens\":512}}");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>An OpenAI chat completions stream: <paramref name="chunks"/> content deltas, a usage chunk and [DONE].</summary>
    public static byte[] OpenAIStream(int chunks = 300)
    {
        var sb = new StringBuilder();
        sb.Append("data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"\"},\"logprobs\":null,\"finish_reason\":null}]}\n\n");
        string[] words = ["För ", "bygglov ", "behöver ", "du ", "en ", "situationsplan", ", ", "fasad", "ritningar ", "och ", "planritning", ". "];
        for (var i = 0; i < chunks; i++)
        {
            sb.Append("data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"system_fingerprint\":\"fp_bench\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"")
                .Append(words[i % words.Length]).Append("\"},\"logprobs\":null,\"finish_reason\":null}]}\n\n");
        }

        sb.Append("data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"choices\":[{\"index\":0,\"delta\":{},\"logprobs\":null,\"finish_reason\":\"stop\"}]}\n\n");
        sb.Append("data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"choices\":[],\"usage\":{\"prompt_tokens\":96,\"completion_tokens\":").Append(chunks).Append(",\"total_tokens\":").Append(96 + chunks).Append("}}\n\n");
        sb.Append("data: [DONE]\n\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>
    /// The same stream as OpenAI and Azure OpenAI send it when <c>stream_options.include_usage</c> is set (the gateway
    /// always sets it): every chunk carries <c>"usage":null</c> and an <c>obfuscation</c> padding string.
    /// </summary>
    public static byte[] OpenAIWireStream(int chunks = 300)
    {
        const string Head = "data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"service_tier\":\"default\",\"system_fingerprint\":\"fp_bench\",\"choices\":[{\"index\":0,\"delta\":";
        var sb = new StringBuilder();
        sb.Append(Head).Append("{\"role\":\"assistant\",\"content\":\"\",\"refusal\":null},\"logprobs\":null,\"finish_reason\":null}],\"usage\":null,\"obfuscation\":\"Xk3\"}\n\n");
        string[] words = ["För ", "bygglov ", "behöver ", "du ", "en ", "situationsplan", ", ", "fasad", "ritningar ", "och ", "planritning", ". "];
        for (var i = 0; i < chunks; i++)
        {
            sb.Append(Head).Append("{\"content\":\"").Append(words[i % words.Length])
                .Append("\"},\"logprobs\":null,\"finish_reason\":null}],\"usage\":null,\"obfuscation\":\"q7Zp\"}\n\n");
        }

        sb.Append(Head).Append("{},\"logprobs\":null,\"finish_reason\":\"stop\"}],\"usage\":null,\"obfuscation\":\"aB\"}\n\n");
        sb.Append("data: {\"id\":\"chatcmpl-bench\",\"object\":\"chat.completion.chunk\",\"created\":1760000000,\"model\":\"bench-chat\",\"service_tier\":\"default\",\"system_fingerprint\":\"fp_bench\",\"choices\":[],\"usage\":{\"prompt_tokens\":96,\"completion_tokens\":")
            .Append(chunks).Append(",\"total_tokens\":").Append(96 + chunks)
            .Append(",\"prompt_tokens_details\":{\"cached_tokens\":0,\"audio_tokens\":0},\"completion_tokens_details\":{\"reasoning_tokens\":0,\"audio_tokens\":0}},\"obfuscation\":\"Zz\"}\n\n");
        sb.Append("data: [DONE]\n\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>An Anthropic Messages stream (passthrough on /v1/messages).</summary>
    public static byte[] AnthropicStream(int chunks = 300)
    {
        var sb = new StringBuilder();
        sb.Append("event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_bench\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-bench\",\"content\":[],\"stop_reason\":null,\"usage\":{\"input_tokens\":96,\"output_tokens\":1}}}\n\n");
        sb.Append("event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n");
        for (var i = 0; i < chunks; i++)
        {
            sb.Append("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"ord \"}}\n\n");
        }

        sb.Append("event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n");
        sb.Append("event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":").Append(chunks).Append("}}\n\n");
        sb.Append("event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>An answer of Amazon Bedrock's Converse API.</summary>
    public static readonly byte[] ConverseResponse = Encoding.UTF8.GetBytes("""
        {"output":{"message":{"role":"assistant","content":[{"text":"Kommunen ansvarar för skola, omsorg och samhällsplanering."}]}},"stopReason":"end_turn","usage":{"inputTokens":96,"outputTokens":42,"totalTokens":138},"metrics":{"latencyMs":412}}
        """);

    /// <summary>A stream of Amazon Bedrock's Converse API, in AWS's binary event stream format.</summary>
    public static byte[] ConverseStream(int chunks = 300)
    {
        var stream = new MemoryStream();
        stream.Write(AwsMessage("messageStart", """{"p":"abcdef","role":"assistant"}"""));
        for (var i = 0; i < chunks; i++)
        {
            stream.Write(AwsMessage("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"ord "},"p":"abcdefghijklmn"}"""));
        }

        stream.Write(AwsMessage("contentBlockStop", """{"contentBlockIndex":0,"p":"abcdef"}"""));
        stream.Write(AwsMessage("messageStop", """{"p":"abcdef","stopReason":"end_turn"}"""));
        stream.Write(AwsMessage("metadata", $$$"""{"metrics":{"latencyMs":412},"p":"abcdef","usage":{"inputTokens":96,"outputTokens":{{{chunks}}},"totalTokens":{{{96 + chunks}}}}}"""));
        return stream.ToArray();
    }

    /// <summary>Lengths, their checksum, headers (name, type 7 = text, value), the payload and the checksum of it all.</summary>
    private static byte[] AwsMessage(string eventType, string payload)
    {
        var headers = new MemoryStream();
        foreach (var (name, value) in ((string, string)[])[(":event-type", eventType), (":content-type", "application/json"), (":message-type", "event")])
        {
            headers.WriteByte((byte)name.Length);
            headers.Write(Encoding.UTF8.GetBytes(name));
            headers.Write([7, 0, (byte)value.Length]);
            headers.Write(Encoding.UTF8.GetBytes(value));
        }

        var body = Encoding.UTF8.GetBytes(payload);
        var message = new byte[16 + (int)headers.Length + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, message.Length);
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(4), (int)headers.Length);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(8), AwsEventReader.Checksum(message.AsSpan(0, 8)));
        headers.ToArray().CopyTo(message, 12);
        body.CopyTo(message, 12 + (int)headers.Length);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(message.Length - 4), AwsEventReader.Checksum(message.AsSpan(0, message.Length - 4)));
        return message;
    }
}

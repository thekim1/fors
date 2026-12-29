using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Amazon;

namespace Fors.Gateway.Tests;

/// <summary>What Amazon Bedrock needs beneath its APIs: signatures, the binary event stream and AWS's errors.</summary>
public sealed class AwsTests
{
    private const string Token = "AQoDYXdzEPT//////////wEXAMPLEtc764bNrC9SAPBSM22wDOk4x4HIZ8j4FZTwdQWLWsKWHGBuFqwAeMicRXmxfpSPfIeoIYRqTflfKD8YUuwthAx7mSEI/qkPpKPi/kMcGdQrmGdeehM4IC1NtBmUpp2wUE8phUZampKsburEDy0KPkyQDYwT7WZ0wq5VSXDvp75YU9HFvlRd8Tx6q6fE8YQcHNVXAkiY9q6d+xo0rKwT38xVqr7ZD0u0iPPkUL64lIZbqBAz+scqKmlzm8FDrypNC9Yjc8fPOLn9FX9KSYvKTr4rvx3iSIlTJabIQwj2ICCR/oLxBA==";

    /// <summary>AWS's own test vectors (https://github.com/awslabs/aws-c-auth, tests/aws-signing-test-suite/v4).</summary>
    [Theory]
    [InlineData("GET", "/", null, "5fa00fa31553b73ebf1942676e86291e8372ff2a2260956d9b8aae1d763fbf31")]
    [InlineData("GET", "/?Param2=value2&Param1=value1", null, "b97d918cfa904a5beff61c982a1b6f458b799221646efd99d3219ec94cdf2500")]
    [InlineData("POST", "/", Token, "85d96828115b5dc0cfc3bd16ad9e210dd772bbebba041836c64533a82be05ead")]
    public void A_request_is_signed_as_AWS_does(string method, string path, string? token, string signature)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "https://example.amazonaws.com" + path);
        AwsSignature.Sign(request, [], new AwsAccessKey("AKIDEXAMPLE", "wJalrXUtnFEMI/K7MDENG+bPxRfiCYEXAMPLEKEY", token), "us-east-1", new DateTimeOffset(2015, 8, 30, 12, 36, 0, TimeSpan.Zero), "service");

        var signed = token is null ? "host;x-amz-date" : "host;x-amz-date;x-amz-security-token";
        request.Headers.GetValues("Authorization").Single().ShouldBe(
            $"AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20150830/us-east-1/service/aws4_request, SignedHeaders={signed}, Signature={signature}");
        request.Headers.GetValues("x-amz-date").Single().ShouldBe("20150830T123600Z");
        request.Headers.TryGetValues("x-amz-security-token", out var tokens).ShouldBe(token is not null);
        tokens?.Single().ShouldBe(token);
    }

    [Theory]
    [InlineData("/model/amazon.titan-embed-text-v2%3A0/invoke", "/model/amazon.titan-embed-text-v2%253A0/invoke")]
    [InlineData("/model/arn%3Aaws%3Abedrock%3Aeu-north-1%3A123456789012%3Ainference-profile%2Feu.x/converse", "/model/arn%253Aaws%253Abedrock%253Aeu-north-1%253A123456789012%253Ainference-profile%252Feu.x/converse")]
    [InlineData("", "/")]
    public void The_path_is_signed_encoded_once_more(string path, string canonical) => AwsSignature.CanonicalPath(path).ShouldBe(canonical);

    [Theory]
    [InlineData("?type=SYSTEM_DEFINED&maxResults=1000", "maxResults=1000&type=SYSTEM_DEFINED")]
    [InlineData("?nextToken=a%2Bb%2F%3D&a", "a=&nextToken=a%2Bb%2F%3D")]
    [InlineData("?b=2&b=1&a=%C3%A5", "a=%C3%A5&b=1&b=2")]
    [InlineData("?", "")]
    public void The_query_is_signed_sorted(string query, string canonical) => AwsSignature.CanonicalQuery(query).ShouldBe(canonical);

    [Theory]
    [InlineData("AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", null)]
    [InlineData("ASIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY:IQoJb3JpZ2luX2VjEA==", "IQoJb3JpZ2luX2VjEA==")]
    [InlineData("  AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY\n", null)]
    public void An_access_key_is_read(string credential, string? token)
    {
        AwsAccessKey.TryParse(credential, out var key).ShouldBeTrue();
        key!.Id[4..].ShouldBe("IOSFODNN7EXAMPLE");
        key.Secret.ShouldBe("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");
        key.SessionToken.ShouldBe(token);
        key.ToString()!.ShouldNotContain(key.Secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("AKIAIOSFODNN7EXAMPLE:")]
    [InlineData("AKIAIOSFODNN7EXAMPLE:short")]
    [InlineData("AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG bPxRfiCYEXAMPLEKEY")]
    [InlineData("AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY:")]
    [InlineData("AKIAIOSFODNN7EXAMPLE:wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY:token:more")]
    [InlineData("ABSKQmVkcm9ja0FQSUtleS1leGFtcGxl")] // a Bedrock API key
    public void Anything_else_is_not_an_access_key(string? credential) => AwsAccessKey.TryParse(credential, out _).ShouldBeFalse();

    /// <summary>AWS's own test vectors (https://github.com/awslabs/aws-c-event-stream, tests).</summary>
    [Fact]
    public async Task An_event_stream_is_read_as_AWS_writes_it()
    {
        AwsEventReader.Checksum(Convert.FromHexString("0000001000000000")).ShouldBe(0x05c248ebu);

        var events = await ReadAsync(StreamFormat.AwsEvents.Read, Convert.FromHexString("0000003D0000002007FD83960C636F6E74656E742D747970650700106170706C69636174696F6E2F6A736F6E7B27666F6F273A27626172277D8D9C08B1"));
        events.ShouldBeEmpty(); // a message that is no event
    }

    [Fact]
    public async Task Events_are_named_by_their_type()
    {
        byte[] stream =
        [
            .. Message("messageStart", """{"role":"assistant"}"""),
            .. Message("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"Hej då"}}"""),
            .. Message("somethingNew", "{}"),
            .. Message("metadata", """{"usage":{"inputTokens":1}}"""),
        ];
        var expected = new[]
        {
            new SseEvent("messageStart", """{"role":"assistant"}"""), new SseEvent("contentBlockDelta", """{"contentBlockIndex":0,"delta":{"text":"Hej då"}}"""),
            new SseEvent("somethingNew", "{}"), new SseEvent("metadata", """{"usage":{"inputTokens":1}}"""),
        };
        (await ReadAsync(StreamFormat.AwsEvents.Read, stream)).ShouldBe(expected);
        (await ReadAsync(StreamFormat.AwsEvents.Read, stream, perRead: 1)).ShouldBe(expected); // however the bytes arrive
        (await ReadAsync(StreamFormat.AwsEvents.Read, stream, perRead: 50)).ShouldBe(expected);
    }

    [Fact]
    public async Task The_models_own_events_are_unpacked()
    {
        const string delta = """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hej"}}""";
        byte[] stream = [.. Chunk("""{"type":"message_start","message":{"id":"m"}}"""), .. Chunk(delta), .. Chunk("""{"type":"message_stop","amazon-bedrock-invocationMetrics":{"inputTokenCount":1}}""")];
        var events = await ReadAsync(StreamFormat.AwsModelEvents.Read, stream);
        events.Select(e => e.EventName).ShouldBe(["message_start", "content_block_delta", "message_stop"]);
        events[1].Data.ShouldBe(delta);
    }

    [Theory]
    [InlineData("throttlingException", "rate_limit_error", 429)]
    [InlineData("validationException", "invalid_request_error", 400)]
    [InlineData("serviceUnavailableException", "overloaded_error", 529)]
    [InlineData("modelTimeoutException", "timeout_error", 504)]
    [InlineData("modelStreamErrorException", "api_error", 500)]
    [InlineData("internalServerException", "api_error", 500)]
    public async Task An_exception_in_a_stream_is_an_error_event(string exception, string type, int status)
    {
        var evt = (await ReadAsync(StreamFormat.AwsEvents.Read, Message(exception, """{"message":"Not now."}""", messageType: "exception"))).ShouldHaveSingleItem();
        evt.EventName.ShouldBe("error");
        var error = JsonNode.Parse(evt.Data)!["error"]!;
        error["type"]!.GetValue<string>().ShouldBe(type);
        error["message"]!.GetValue<string>().ShouldBe("Not now.");
        StreamErrors.Read(evt)!.StatusCode.ShouldBe(status);
    }

    [Fact]
    public async Task A_damaged_or_cut_stream_is_an_error()
    {
        var message = Message("messageStart", """{"role":"assistant"}""");
        var damaged = message.ToArray();
        damaged[^6] ^= 1;
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(StreamFormat.AwsEvents.Read, damaged));
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(StreamFormat.AwsEvents.Read, message[..^1]));
        await Should.ThrowAsync<InvalidDataException>(() => ReadAsync(StreamFormat.AwsEvents.Read, Encoding.UTF8.GetBytes("<html>Not an event stream</html>")));
    }

    /// <summary>Answers seen from AWS, or in its documentation.</summary>
    [Theory]
    [InlineData(403, "AccessDeniedException:http://internal.amazon.com/coral/com.amazon.bedrock/", """{"Message":"Invalid API Key format: Must start with pre-defined prefix"}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(403, "AccessDeniedException", """{"Message":"Authentication failed: Please make sure your API Key is valid."}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(403, "UnrecognizedClientException", """{"message":"The security token included in the request is invalid."}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(403, "InvalidSignatureException", """{"message":"Credential should be scoped to a valid region."}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(403, "AccessDeniedException", """{"message":"User: arn:aws:iam::123456789012:user/x is not authorized to perform: bedrock:InvokeModel"}""", ProviderFailureCause.AccessDenied, "permission_error")]
    [InlineData(401, null, """{"error":{"message":"Access denied","type":"permission_denied_error","param":null,"code":"access_denied"}}""", ProviderFailureCause.AccessDenied, "permission_denied_error")]
    [InlineData(401, null, """{"error":{"message":"Bad key","type":"authentication_error","param":null,"code":"invalid_api_key"}}""", ProviderFailureCause.CredentialRejected, "authentication_error")]
    [InlineData(400, "ValidationException", """{"message":"The provided model identifier is invalid."}""", ProviderFailureCause.ModelNotFound, "not_found_error")]
    [InlineData(400, "ValidationException", """{"message":"Invocation of model ID anthropic.claude-x with on-demand throughput isn’t supported. Retry your request with the ID or ARN of an inference profile that contains this model."}""", ProviderFailureCause.ModelNotFound, "not_found_error")]
    [InlineData(400, "ValidationException", """{"message":"Operation not allowed"}""", ProviderFailureCause.AccessDenied, "permission_error")]
    [InlineData(400, "ValidationException", """{"message":"The model returned the following errors: temperature: must be less than or equal to 1"}""", ProviderFailureCause.RequestRejected, "invalid_request_error")]
    [InlineData(404, "ResourceNotFoundException", """{"message":"Could not resolve the foundation model."}""", ProviderFailureCause.ModelNotFound, "not_found_error")]
    [InlineData(429, "ThrottlingException", """{"message":"Too many requests"}""", ProviderFailureCause.RateLimited, "rate_limit_error")]
    [InlineData(400, "ServiceQuotaExceededException", """{"message":"Too many tokens per day"}""", ProviderFailureCause.RateLimited, "rate_limit_error")]
    [InlineData(408, "ModelTimeoutException", """{"message":"Took too long"}""", ProviderFailureCause.Timeout, "timeout_error")]
    [InlineData(424, "ModelErrorException", """{"message":"The model failed"}""", ProviderFailureCause.ServerError, "api_error")]
    [InlineData(503, "ServiceUnavailableException", """{"message":"Try again"}""", ProviderFailureCause.ServerError, "api_error")]
    public void An_error_has_the_cause_AWS_means(int status, string? exception, string body, ProviderFailureCause cause, string type)
    {
        using var response = new HttpResponseMessage((HttpStatusCode)status);
        if (exception is not null)
        {
            response.Headers.TryAddWithoutValidation(AwsErrors.ErrorTypeHeader, exception);
        }

        var failure = AwsErrors.Failure(response, body, null);
        failure.Cause.ShouldBe(cause);
        failure.StatusCode.ShouldBe(status);
        var error = JsonNode.Parse(failure.Body!)!["error"]!;
        error["type"]!.GetValue<string>().ShouldBe(type);
        error["message"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
    }

    /// <summary>A client can make AWS quote it: that must never pause the provider for everyone.</summary>
    [Fact]
    public void Text_from_the_client_does_not_look_like_a_wrong_key()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        response.Headers.TryAddWithoutValidation(AwsErrors.ErrorTypeHeader, "ValidationException");
        var failure = AwsErrors.Failure(response, """{"message":"Invalid tool name 'Authentication failed: The security token included in the request is invalid'"}""", null);
        failure.Cause.ShouldBe(ProviderFailureCause.RequestRejected);
        failure.PausesProvider.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("[]")]
    [InlineData("""{"error":"text"}""")]
    public void An_error_in_another_shape_goes_by_its_status(string body)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadGateway);
        var failure = AwsErrors.Failure(response, body, TimeSpan.FromSeconds(3));
        failure.Cause.ShouldBe(ProviderFailureCause.ServerError);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(3));
        failure.Message().ShouldBe(AwsErrors.DefaultMessage);
    }

    /// <summary>A message of AWS's event stream with the headers Bedrock sends.</summary>
    internal static byte[] Message(string name, string payload, string messageType = "event")
    {
        var headers = new MemoryStream();
        foreach (var (header, value) in ((string, string)[])[(messageType == "exception" ? ":exception-type" : ":event-type", name), (":content-type", "application/json"), (":message-type", messageType)])
        {
            headers.WriteByte((byte)header.Length);
            headers.Write(Encoding.UTF8.GetBytes(header));
            headers.WriteByte(7); // a string
            headers.WriteByte(0);
            headers.WriteByte((byte)value.Length);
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

    /// <summary>One of the model's own events as InvokeModelWithResponseStream sends it.</summary>
    internal static byte[] Chunk(string modelEvent) =>
        Message("chunk", $$"""{"bytes":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes(modelEvent))}}","p":"abcdefgh"}""");

    private static async Task<List<SseEvent>> ReadAsync(StreamEventReader read, byte[] bytes, int perRead = int.MaxValue)
    {
        var events = new List<SseEvent>();
        await foreach (var evt in read(new SlowStream(bytes, perRead), TestContext.Current.CancellationToken, null, ProviderCall.DefaultMaxAnswerBytes))
        {
            events.Add(evt.Detached());
        }

        return events;
    }

    /// <summary>Gives at most a number of bytes at a time, as a network does.</summary>
    private sealed class SlowStream(byte[] bytes, int perRead) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, perRead)], cancellationToken);
    }
}

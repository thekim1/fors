using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Domain.Requests;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Providers.Amazon;
using Fors.Infrastructure.Providers.Anthropic;
using Fors.Infrastructure.Providers.Google;
using Fors.Infrastructure.Providers.OpenAI;

namespace Fors.Gateway.Tests;

/// <summary>
/// A provider that answers what a test tells it to, called through the real adapter with the same view of the provider and the same rewritten request as in
/// the gateway. Keeps what was sent.
/// </summary>
internal sealed class FakeProvider : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _answers = new();
    private readonly ProviderHttpClient _http;

    public FakeProvider(TimeProvider? time = null)
    {
        _http = new ProviderHttpClient(this) { Time = time ?? TimeProvider.System };
        Adapters = [new AnthropicAdapter(_http, _http.Time), new BedrockAdapter(_http, _http.Time), new GoogleAdapter(_http, _http.Time), new OpenAICompatibleAdapter(_http)];
    }

    public IReadOnlyList<IProviderAdapter> Adapters { get; }

    public ProviderHttpClient Http => _http;

    public List<Sent> Requests { get; } = [];

    /// <summary>The parameters that were left out of what was sent, of all requests.</summary>
    public SortedSet<string> Ignored { get; } = new(StringComparer.Ordinal);

    /// <summary>The parameters that a request policy added to the request, as far as the adapter knows.</summary>
    public IReadOnlySet<string>? PolicyParameters { get; init; }

    /// <summary>What was sent to Google to get an access token; not among the <see cref="Requests"/>.</summary>
    public List<Sent> TokenRequests { get; } = [];

    /// <summary>What Google answers to that.</summary>
    public Func<HttpResponseMessage> TokenAnswer { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent("""{"access_token":"google-token","expires_in":3599,"token_type":"Bearer"}""", Encoding.UTF8, "application/json"),
    };

    /// <summary>The one request that was sent.</summary>
    public Sent Request => Requests.ShouldHaveSingleItem();

    public string Credential { get; init; } = "test-key";
    public ProviderAuthMode AuthMode { get; init; } = ProviderAuthMode.Bearer;

    /// <summary>Answers by what was asked, instead of in turn.</summary>
    public Func<Sent, HttpResponseMessage>? Answer { get; init; }

    /// <summary>The next answer. The last one is given again for every request after it.</summary>
    public FakeProvider Answers(string body, HttpStatusCode status = HttpStatusCode.OK, string contentType = "application/json", params (string Name, string Value)[] headers) =>
        Answers(Encoding.UTF8.GetBytes(body), status, contentType, headers);

    public FakeProvider Answers(byte[] body, HttpStatusCode status = HttpStatusCode.OK, string contentType = "application/json", params (string Name, string Value)[] headers)
    {
        _answers.Enqueue(() =>
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
            response.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            foreach (var (name, value) in headers)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }

            return response;
        });
        return this;
    }

    public Task<ProviderResult> SendAsync(ProviderType type, string baseUrl, string model, GatewayEndpoint endpoint, string body, ModelKind kind = ModelKind.Chat, string? baseModel = null, bool wantsUsage = false) =>
        SendAsync(type, baseUrl, model, endpoint, JsonNode.Parse(body)!.AsObject(), kind, baseModel, wantsUsage);

    public Task<ProviderResult> SendAsync(ProviderType type, string baseUrl, string model, GatewayEndpoint endpoint, JsonObject body, ModelKind kind = ModelKind.Chat, string? baseModel = null,
        bool wantsUsage = false)
    {
        var provider = new ProviderAccount { Name = "test", Type = type, BaseUrl = ProviderViews.RequestBaseUrl(type, baseUrl), AuthMode = AuthMode };
        var deployment = new ModelDeployment { Name = "test", UpstreamModel = model, BaseModel = baseModel, Kind = kind };
        var streamed = RequestRewriter.IsStreaming(body);
        RequestRewriter.Apply(body, endpoint, model, deployment.ParameterProfile, streamed, Ignored);
        return Adapters.Single(adapter => adapter.CanHandle(type)).SendAsync(
            new ProviderCall(ProviderViews.Of(provider, deployment), deployment, endpoint, body, streamed, Credential, wantsUsage, PolicyParameters: PolicyParameters, Ignored: Ignored), TestContext.Current.CancellationToken);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var headers = request.Headers.Concat(request.Content?.Headers.AsEnumerable() ?? [])
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        lock (Requests)
        {
            if (request.RequestUri == GoogleAccessTokens.TokenAddress)
            {
                TokenRequests.Add(new Sent(request.RequestUri, headers, body));
                return TokenAnswer();
            }

            var sent = new Sent(request.RequestUri!, headers, body);
            Requests.Add(sent);
            return Answer is not null ? Answer(sent) : (_answers.Count > 1 ? _answers.Dequeue() : _answers.Peek())();
        }
    }

    internal sealed record Sent(Uri Address, IReadOnlyDictionary<string, string> Headers, byte[] Body)
    {
        public JsonObject Json => JsonNode.Parse(Body)!.AsObject();

        public string Text => Encoding.UTF8.GetString(Body);

        /// <summary>The address as it goes on the wire.</summary>
        public string Path => Address.PathAndQuery;
    }
}

internal static class ProviderResults
{
    public static JsonObject Json(this ProviderResult result) => JsonNode.Parse(result.ShouldBeOfType<ProviderJsonResult>().Body.Span)!.AsObject();

    public static ProviderFailure Failure(this ProviderResult result) => result.ShouldBeOfType<ProviderFailure>();

    /// <summary>The message in the error body of a failure.</summary>
    public static string Message(this ProviderFailure failure) => JsonNode.Parse(failure.Body!)!["error"]!["message"]!.GetValue<string>();

    public static async Task<List<SseEvent>> EventsAsync(this ProviderResult result)
    {
        var events = new List<SseEvent>();
        await foreach (var evt in result.ShouldBeOfType<ProviderStreamResult>().Events)
        {
            events.Add(evt.Detached());
        }

        return events;
    }
}

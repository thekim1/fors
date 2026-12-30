using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers.Google;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>Calls one provider with its credential, for the pages and details of its model list.</summary>
internal sealed class ProviderConnection(HttpClient http, ProviderModels provider, string? credential)
{
    /// <summary>How long reading the list may take, and then the details of its models.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>The largest answer that is read, held in memory while it is parsed.</summary>
    internal const int MaxAnswerBytes = 16 * 1024 * 1024;

    /// <summary>The largest answer about one model; several are read at once.</summary>
    internal const int MaxDetailBytes = 1024 * 1024;

    /// <summary>What all answers of one discovery may be together.</summary>
    internal const int MaxTotalBytes = 64 * 1024 * 1024;

    private long _bytesLeft = MaxTotalBytes;

    /// <summary>For a Google service account: one access token for all pages.</summary>
    private readonly GoogleAccessTokens _googleTokens = new(http, TimeProvider.System);

    /// <summary>The answer to a GET; a status that is not a success becomes a fault with the provider's hint.</summary>
    public async Task<JsonNode?> GetAsync(Uri uri, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, uri, null, ct);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiFaultException(502, $"The provider answered {(int)response.StatusCode}. {provider.Hint(response.StatusCode)}");
        }

        try
        {
            return await ReadAsync(response.Content, MaxAnswerBytes, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new ApiFaultException(502, Interlocked.Read(ref _bytesLeft) <= 0
                ? $"The provider's list is larger than {MaxTotalBytes / (1024 * 1024)} MB in all and was not read."
                : $"The provider's answer is larger than {MaxAnswerBytes / (1024 * 1024)} MB and was not read.");
        }
    }

    /// <summary>The answer to a POST of <paramref name="body"/>, or null when the status is not a success.</summary>
    public async Task<JsonNode?> TryPostAsync<T>(Uri uri, T body, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Post, uri, JsonContent.Create(body), ct);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        return response.IsSuccessStatusCode ? await ReadAsync(response.Content, MaxDetailBytes, ct) : null;
    }

    /// <summary>
    /// The answer as JSON. One larger than <paramref name="maxBytes"/>, or than what is left of <see cref="MaxTotalBytes"/>, is given up as soon
    /// as it is, whatever length it claims (<see cref="HttpRequestException"/>).
    /// </summary>
    private async Task<JsonNode?> ReadAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        // Taken before it is read, so that answers read at the same time share what is left; what was not used is given back.
        var left = Interlocked.Add(ref _bytesLeft, -maxBytes) + maxBytes;
        await content.LoadIntoBufferAsync(Math.Clamp(left, 0, maxBytes), ct);
        Interlocked.Add(ref _bytesLeft, maxBytes - (content.Headers.ContentLength ?? 0));
        return JsonNode.Parse(await content.ReadAsStringAsync(ct));
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, Uri uri, HttpContent? content, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, uri) { Content = content };
        try
        {
            await provider.AuthenticateAsync(request, credential, _googleTokens, ct);
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }
}

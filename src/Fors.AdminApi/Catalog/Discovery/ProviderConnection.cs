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
            return await ReadAsync(response.Content, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new ApiFaultException(502, $"The provider's answer is larger than {MaxAnswerBytes / (1024 * 1024)} MB and was not read.");
        }
    }

    /// <summary>The answer to a POST of <paramref name="body"/>, or null when the status is not a success.</summary>
    public async Task<JsonNode?> TryPostAsync<T>(Uri uri, T body, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Post, uri, JsonContent.Create(body), ct);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        return response.IsSuccessStatusCode ? await ReadAsync(response.Content, ct) : null;
    }

    /// <summary>The answer as JSON. One larger than <see cref="MaxAnswerBytes"/> is given up as soon as it is, whatever length it claims (<see cref="HttpRequestException"/>).</summary>
    private static async Task<JsonNode?> ReadAsync(HttpContent content, CancellationToken ct)
    {
        await content.LoadIntoBufferAsync(MaxAnswerBytes, ct);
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

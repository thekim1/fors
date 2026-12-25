using System.Text.Json.Nodes;
using Fors.Infrastructure.Providers.Google;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>Calls one provider with its credential, for the pages and details of its model list.</summary>
internal sealed class ProviderConnection(HttpClient http, ProviderModels provider, string? credential)
{
    /// <summary>How long reading the list may take, and then the details of its models.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>For a Google service account: one access token for all pages.</summary>
    private readonly GoogleAccessTokens _googleTokens = new(http, TimeProvider.System);

    /// <summary>The answer to a GET; a status that is not a success becomes a fault with the provider's hint.</summary>
    public async Task<JsonNode?> GetAsync(Uri uri, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, uri, null, ct);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        return response.IsSuccessStatusCode
            ? JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))
            : throw new ApiFaultException(502, $"The provider answered {(int)response.StatusCode}. {provider.Hint(response.StatusCode)}");
    }

    /// <summary>The answer to a POST of <paramref name="body"/>, or null when the status is not a success.</summary>
    public async Task<JsonNode?> TryPostAsync<T>(Uri uri, T body, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Post, uri, JsonContent.Create(body), ct);
        using var response = await http.SendAsync(request, ct);
        return response.IsSuccessStatusCode ? JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) : null;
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

using System.Text.Json.Nodes;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>Calls one provider with its credential, for the pages and details of its model list.</summary>
internal sealed class ProviderConnection(HttpClient http, ProviderModels provider, string? credential)
{
    /// <summary>How long reading the list may take, and then the details of its models.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>The answer to a GET; a status that is not a success becomes a fault with the provider's hint.</summary>
    public async Task<JsonNode?> GetAsync(Uri uri, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, uri);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        return response.IsSuccessStatusCode
            ? JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))
            : throw new ApiFaultException(502, $"The provider answered {(int)response.StatusCode}. {provider.Hint(response.StatusCode)}");
    }

    /// <summary>The answer to a POST of <paramref name="body"/>, or null when the status is not a success.</summary>
    public async Task<JsonNode?> TryPostAsync<T>(Uri uri, T body, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, uri);
        request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        return response.IsSuccessStatusCode ? JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) : null;
    }

    private HttpRequestMessage Request(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        provider.Authenticate(request, credential);
        return request;
    }
}

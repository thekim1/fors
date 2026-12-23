using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Ollama and Ollama Cloud. The OpenAI-compatible base URL ends in <c>/v1</c>; the model list lives on the native
/// <c>/api</c>, where <c>/api/show</c> also reports the capabilities and context length of each model.
/// </summary>
/// <param name="detailsTimeout">How long all details may take together; <see cref="ProviderConnection.Timeout"/> when not given.</param>
internal sealed class OllamaModels(ProviderAccount provider, TimeSpan? detailsTimeout = null) : ProviderModels(provider)
{
    private const int DetailsAtOnce = 8;

    private sealed record Details(string[] Capabilities, long? ContextLength)
    {
        public static readonly Details None = new([], null);
    }

    public override Uri ListUri => Native("api/tags");

    private Uri Native(string path) => Address(() => ProviderTransport.BuildUri(WithoutVersionSegment(Provider.BaseUrl), path));

    public override async Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(detailsTimeout ?? ProviderConnection.Timeout);
        using var gate = new SemaphoreSlim(DetailsAtOnce);
        var show = Native("api/show");
        var models = await Task.WhenAll(items.OfType<JsonObject>().Select(async item => Map(item, await DetailsAsync(item))));
        return [.. models.OfType<DiscoveredModel>()];

        // Best effort: a model whose details fail, or do not come in time, is still listed.
        async Task<Details> DetailsAsync(JsonObject item)
        {
            if ((ModelEntry.Text(item, "model") ?? ModelEntry.Text(item, "name")) is not { } name)
            {
                return Details.None;
            }
            try
            {
                await gate.WaitAsync(timeout.Token);
                try
                {
                    return Read(await connection.TryPostAsync(show, new { model = name }, timeout.Token));
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                return Details.None;
            }
        }
    }

    private static DiscoveredModel? Map(JsonObject item, Details details) =>
        ModelEntry.Map(item, details.Capabilities) is { } model
            ? model with { ContextWindow = details.ContextLength is { } length ? ModelEntry.Context(length) : model.ContextWindow }
            : null;

    private static Details Read(JsonNode? body)
    {
        if (body is not JsonObject answer)
        {
            return Details.None;
        }
        var capabilities = answer["capabilities"] is JsonArray listed
            ? listed.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToArray()
            : [];
        // The key names the architecture: "llama.context_length", "gemma3.context_length" …
        var context = (answer["model_info"] as JsonObject)?
            .Where(i => i.Key.EndsWith(".context_length", StringComparison.Ordinal))
            .Select(i => i.Value is JsonValue v && v.TryGetValue<long>(out var l) ? l : (long?)null)
            .FirstOrDefault(l => l is not null);
        return new Details(capabilities, context);
    }

    /// <summary>The base URL without a trailing <c>/v1</c> path segment (its query string is kept).</summary>
    private static string WithoutVersionSegment(string baseUrl)
    {
        var queryStart = baseUrl.IndexOf('?', StringComparison.Ordinal);
        var path = (queryStart < 0 ? baseUrl : baseUrl[..queryStart]).TrimEnd('/');
        var query = queryStart < 0 ? string.Empty : baseUrl[queryStart..];
        return (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path) + query;
    }
}

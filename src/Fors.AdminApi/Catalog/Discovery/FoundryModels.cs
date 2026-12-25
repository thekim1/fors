using System.Net;
using System.Text.Json.Nodes;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers.Google;

namespace Fors.AdminApi.Catalog.Discovery;

/// <summary>
/// Azure AI Foundry. <c>/openai/v1/models</c> lists every model the resource could deploy; the project API lists the
/// deployments. A Foundry provider lists every deployment, Claude included (the gateway sends Claude to the resource's
/// Anthropic API); an Anthropic provider at a Foundry address only the Claude ones (<paramref name="claudeOnly"/>).
/// </summary>
internal sealed class FoundryModels(ProviderAccount provider, bool claudeOnly) : ProviderModels(provider)
{
    public override Uri ListUri => Address(() => FoundryEndpoint.DeploymentsUri(Provider.BaseUrl));

    public override ValueTask AuthenticateAsync(HttpRequestMessage request, string? credential, GoogleAccessTokens googleTokens, CancellationToken ct)
    {
        if (Provider.AuthMode == ProviderAuthMode.XApiKeyHeader)
        {
            // Claude on Foundry takes x-api-key or api-key; the project API only api-key.
            request.Headers.TryAddWithoutValidation("api-key", credential);
            return ValueTask.CompletedTask;
        }
        return base.AuthenticateAsync(request, credential, googleTokens, ct);
    }

    public override string Hint(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Check that the API key belongs to the Foundry resource and allows the project API.",
        HttpStatusCode.NotFound when FoundryEndpoint.ProjectName(Provider.BaseUrl) is null =>
            "Use the project address from the Foundry portal (https://<resource>.services.ai.azure.com/api/projects/<project>) as the base URL, so the models can be listed.",
        HttpStatusCode.NotFound => "Check the project name in the base URL (https://<resource>.services.ai.azure.com/api/projects/<project>).",
        _ => base.Hint(status),
    };

    /// <summary>
    /// The project API pages its deployments (<c>value</c>, <c>nextLink</c>); returns them as one <c>value</c> array.
    /// Only links on the same host are followed, so the credential never leaves the resource.
    /// </summary>
    public override async Task<(JsonNode? Body, bool Complete)> ReadAsync(ProviderConnection connection, CancellationToken ct)
    {
        var (first, complete) = await base.ReadAsync(connection, ct);
        if (first is not JsonObject)
        {
            return (first, complete);
        }

        var listUri = ListUri;
        var page = first;
        var all = new JsonArray();
        var last = false;
        for (var i = 0; i < MaxPages && page is JsonObject obj && obj["value"] is JsonArray value; i++)
        {
            foreach (var item in value.ToArray())
            {
                value.Remove(item);
                all.Add(item);
            }
            if (ModelEntry.Text(obj, "nextLink") is not { Length: > 0 } next)
            {
                last = true;
                break;
            }
            if (!Uri.TryCreate(listUri, next, out var nextUri) ||
                !string.Equals(nextUri.Host, listUri.Host, StringComparison.OrdinalIgnoreCase) || nextUri.Scheme != listUri.Scheme)
            {
                break;
            }
            page = await connection.GetAsync(nextUri, ct);
        }
        return (new JsonObject { ["value"] = all }, complete && last);
    }

    /// <summary>Deployments get a price from the Azure list prices, when they are given and the list is unambiguous.</summary>
    public override async Task<IReadOnlyList<DiscoveredModel>> MapAsync(JsonArray items, ProviderConnection connection, DiscoverySources sources, CancellationToken ct)
    {
        var meters = sources.AzurePrices is null ? [] : await sources.AzurePrices(ct);
        return [.. items.OfType<JsonObject>().Where(item => !claudeOnly || IsClaude(item)).Select(item => Map(item, meters)).OfType<DiscoveredModel>()];
    }

    /// <summary>Claude deployments are served by Foundry's Anthropic API, every other model by its OpenAI v1 API.</summary>
    private static bool IsClaude(JsonObject deployment) =>
        string.Equals(ModelEntry.Text(deployment, "modelPublisher"), "Anthropic", StringComparison.OrdinalIgnoreCase) ||
        (ModelEntry.Text(deployment, "modelName") ?? string.Empty).StartsWith("claude", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Requests name the deployment, so it is the model id; the model behind it decides the kind, and its model, version and
    /// SKU find the Azure list price. The SKU suggests where it processes data (<see cref="SuggestedResidency"/>), and its
    /// publisher where a reranker is called.
    /// </summary>
    private DiscoveredModel? Map(JsonObject item, IReadOnlyList<AzurePriceMeter> meters)
    {
        var name = ModelEntry.Text(item, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var model = ModelEntry.Text(item, "modelName") ?? name;
        var version = ModelEntry.Text(item, "modelVersion");
        var sku = item["sku"] is JsonObject type ? ModelEntry.Text(type, "name") : null;
        var capabilities = Capabilities(item);
        bool Can(string task) => capabilities.Any(c => c.Contains(task, StringComparison.Ordinal));

        var known = ModelEntry.Named(model);
        var suggestion = AzurePriceMatcher.Suggest(meters, model, version, sku);
        var display = string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ? name : $"{name} ({model})";
        return known with
        {
            Id = name,
            DisplayName = version is { Length: > 0 } ? $"{display}, version {version}" : display,
            Kind = Can("rerank") ? ModelKind.Rerank : known.Kind == ModelKind.Chat && Can("embed") ? ModelKind.Embedding : known.Kind,
            // The tasks are the model's kind; what is left are its capabilities.
            Features = ModelEntry.Features(capabilities.Where(c =>
                !c.Contains("completion", StringComparison.Ordinal) && !c.Contains("embed", StringComparison.Ordinal) && !c.Contains("rerank", StringComparison.Ordinal))),
            Price = suggestion?.Price,
            PriceSource = suggestion is { } s ? $"Azure list price: {string.Join(", ", s.Meters)}" : null,
            BaseModel = model,
            Publisher = ModelEntry.Text(item, "modelPublisher") is { Length: > 0 } publisher ? publisher : null,
            Residency = SuggestedResidency(sku, Provider.Residency),
        };
    }

    /// <summary>The names of the <c>capabilities</c> that are true (<c>true</c> or <c>"true"</c>).</summary>
    private static string[] Capabilities(JsonObject item) => item["capabilities"] is JsonObject flags
        ? [.. flags
            .Where(f => f.Value is JsonValue v && (v.TryGetValue<bool>(out var on) ? on : v.TryGetValue<string>(out var s) && bool.TryParse(s, out var parsed) && parsed))
            .Select(f => f.Key.Replace('_', ' ').ToLowerInvariant())]
        : [];

    /// <summary>
    /// Where a Foundry deployment of SKU <paramref name="sku"/> processes data, as a suggestion the admin confirms: a global
    /// deployment (<c>GlobalStandard</c>, <c>GlobalProvisionedManaged</c>, <c>GlobalBatch</c>) anywhere Azure has capacity, so
    /// External; a data zone deployment (<c>DataZone…</c>) within the resource's zone, which is the EU zone when the resource
    /// is in the EU (the provider's residency is Eu) and otherwise taken as External; a regional one (<c>Standard</c>,
    /// <c>ProvisionedManaged</c>) or an unknown SKU where the resource is, so null (the provider's).
    /// </summary>
    internal static DataResidency? SuggestedResidency(string? sku, DataResidency providerResidency) =>
        sku is null ? null
        : sku.StartsWith("Global", StringComparison.OrdinalIgnoreCase) ? DataResidency.External
        : sku.StartsWith("DataZone", StringComparison.OrdinalIgnoreCase) ? (providerResidency == DataResidency.Eu ? DataResidency.Eu : DataResidency.External)
        : null;
}

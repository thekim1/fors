using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Catalog.Pricing;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Catalog;

public sealed record DiscoveredPrice(
    decimal InputPerMillionUsd, decimal CachedInputPerMillionUsd, decimal OutputPerMillionUsd,
    decimal AudioInputPerMillionUsd = 0, decimal AudioOutputPerMillionUsd = 0, decimal PerImageUsd = 0,
    decimal? CacheWriteInputPerMillionUsd = null, decimal AudioPerMinuteUsd = 0, decimal PerPageUsd = 0,
    decimal PerMegapixelUsd = 0);

public sealed record DiscoveredModel(
    string Id,
    string DisplayName,
    ModelKind Kind,
    ParameterProfile ParameterProfile,
    int? ContextWindow,
    string[] Features,
    DiscoveredPrice? Price,
    bool AlreadyAdded,
    string? PriceSource = null,
    string? Description = null,
    string? BaseModel = null,
    string? Publisher = null,
    DataResidency? Residency = null,
    // What the provider expects when it differs from Id (GDM bills quality=advanced as docling-advanced, but the
    // request still goes to docling with the quality field). Null means Id.
    string? UpstreamModel = null,
    // The day the provider retires the model, when it publishes one (docs/model-availability.md, Retirement dates).
    DateOnly? RetiresOn = null);

/// <summary>What discovery found, the listing it read and, for a GDM provider, the public catalogue.</summary>
public sealed record Discovery(DiscoveredModel[] Models, ModelListing Listing, GdmCatalog? Gdm);

/// <summary>
/// Lists the models an upstream provider exposes, using the provider's stored credential. Doubles as a
/// connection test. Providers rarely publish prices or capabilities, so those fields are best effort.
/// </summary>
public static partial class ModelDiscovery
{
    public const string HttpClientName = "provider-discovery";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Models the gateway has no endpoint for (speech synthesis, video, moderation, chat with audio).</summary>
    [GeneratedRegex(@"(^|[-/])(tts|sora)|moderation|audio", RegexOptions.IgnoreCase)]
    private static partial Regex UnsupportedModel();

    /// <summary>Image generation and editing, served by /v1/images/generations and /v1/images/edits.</summary>
    [GeneratedRegex(@"(^|[-/])(dall-e|gpt-image|chatgpt-image|imagen|flux|stable-diffusion|sdxl)", RegexOptions.IgnoreCase)]
    private static partial Regex ImageModel();

    /// <summary>Speech to text, served by /v1/audio/transcriptions, /v1/audio/translations and live on /v1/realtime.</summary>
    [GeneratedRegex(@"whisper|transcribe", RegexOptions.IgnoreCase)]
    private static partial Regex TranscriptionModel();

    /// <summary>Live speech translation (interpreting), served by /v1/realtime/translations.</summary>
    [GeneratedRegex(@"realtime-translate|live-translate", RegexOptions.IgnoreCase)]
    private static partial Regex SpeechTranslationModel();

    /// <summary>Rerankers (bge-reranker, Cohere rerank, jina-reranker …), served by /v1/rerank.</summary>
    [GeneratedRegex(@"rerank", RegexOptions.IgnoreCase)]
    private static partial Regex RerankModel();

    /// <summary>Realtime conversation models, served by /v1/realtime.</summary>
    [GeneratedRegex(@"realtime", RegexOptions.IgnoreCase)]
    private static partial Regex RealtimeModel();

    [GeneratedRegex(@"^(o\d|gpt-[5-9])", RegexOptions.IgnoreCase)]
    private static partial Regex ReasoningModel();

    /// <summary>
    /// The provider's models. With <paramref name="requireHttps"/> (production) only an https base URL is called, the same
    /// rule the gateway applies to provider calls. Foundry deployments get a price from <paramref name="azurePrices"/>, the
    /// Azure list prices, when it is given and the list is unambiguous. When the provider is in the models.dev list
    /// (<paramref name="modelList"/>: Anthropic, Ollama Cloud, OpenAI, OpenRouter), a model gets what the provider does not
    /// report from it: price, capability tags, context window and a description; an Azure deployment is looked up by the model
    /// behind it (<c>BaseModel</c>). A Foundry provider lists every deployment, Claude included (the gateway sends Claude to
    /// the resource's Anthropic API); an Anthropic provider at a Foundry address only the Claude ones.
    /// </summary>
    public static async Task<DiscoveredModel[]> DiscoverAsync(
        ProviderAccount provider, HttpClient http, CredentialProtector protector, bool requireHttps, CancellationToken ct,
        Func<CancellationToken, Task<IReadOnlyList<AzurePriceMeter>>>? azurePrices = null,
        Func<CancellationToken, Task<ModelList>>? modelList = null,
        Func<CancellationToken, Task<GdmCatalog>>? gdmCatalog = null,
        GdmExchangeRate? gdmRate = null) =>
        (await DiscoverWithListingAsync(provider, http, protector, requireHttps, ct, azurePrices, modelList, gdmCatalog, gdmRate)).Models;

    /// <summary>As <see cref="DiscoverAsync"/>, with the listing it read (which models the provider lists, and whether the list was complete).</summary>
    public static async Task<Discovery> DiscoverWithListingAsync(
        ProviderAccount provider, HttpClient http, CredentialProtector protector, bool requireHttps, CancellationToken ct,
        Func<CancellationToken, Task<IReadOnlyList<AzurePriceMeter>>>? azurePrices = null,
        Func<CancellationToken, Task<ModelList>>? modelList = null,
        Func<CancellationToken, Task<GdmCatalog>>? gdmCatalog = null,
        GdmExchangeRate? gdmRate = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var call = Prepare(provider, protector, requireHttps);
        var listing = await FetchAsync(call, http, ct);
        var items = listing.Items;
        var (anthropic, gdm, ollama, foundry) = (call.Anthropic, call.Gdm, call.Ollama, call.Foundry);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        if (ollama)
        {
            await EnrichOllamaAsync(items, http, call.CreateRequest, Build(call.BaseUrl, "api/show"), timeout.Token);
        }

        var existing = provider.Deployments.Select(d => d.UpstreamModel).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<AzurePriceMeter> meters = foundry && azurePrices is not null ? await azurePrices(ct) : [];
        var list = modelList is not null && ModelList.ProviderId(provider) is not null ? await modelList(ct) : ModelList.Empty;
        // GDM's authenticated list has ids only; its public catalogue supplies the type, context and list price. A
        // failure there must not stop discovery: the known-id map still classifies the models GDM ships today.
        GdmCatalog? gdmModels = null;
        if (gdm && gdmCatalog is not null)
        {
            try
            {
                gdmModels = await gdmCatalog(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                gdmModels = GdmCatalog.Empty;
            }
        }

        var discovered = items.OfType<JsonObject>()
            .Where(item => !foundry || !anthropic || IsAnthropic(item))
            .Select(item => gdm ? MapGdm(item, existing, gdmModels, gdmRate, provider.RiksbankExchangeRate)
                : foundry ? MapDeployment(item, existing, meters, provider.Residency)
                : Map(item, existing))
            .OfType<DiscoveredModel>()
            .Select(m => list.Find(provider, m.BaseModel ?? m.Id) is { } found ? Enrich(m, found) : m)
            .Where(m => m.Kind != ModelKind.Chat || !UnsupportedModel().IsMatch(m.Id))
            .ToList();

        // GDM documents quality=advanced as a separate billing model, docling-advanced, but it is not in /models and
        // the request is still a docling request with quality=advanced. Offer it so an admin can give it its own
        // per-page price and route advanced requests to it. Its public price is used if GDM publishes one; otherwise
        // the price is entered by hand, since no price is guessed.
        if (gdm && discovered.Any(m => string.Equals(m.Id, "docling", StringComparison.OrdinalIgnoreCase)) &&
            !discovered.Any(m => string.Equals(m.Id, GdmModelKinds.AdvancedDocument, StringComparison.OrdinalIgnoreCase)))
        {
            var advanced = MapGdm(new JsonObject { ["id"] = GdmModelKinds.AdvancedDocument }, existing, gdmModels, gdmRate, provider.RiksbankExchangeRate)!;
            discovered.Add(advanced with
            {
                Description = "Docling advanced (VLM/Granite Docling) for difficult pages; requests are sent to docling with quality=advanced.",
                // The price follows this billing name, not the upstream docling model, so it never picks up docling's price.
                BaseModel = GdmModelKinds.AdvancedDocument,
                PriceSource = advanced.PriceSource ??
                    "GDM bills quality=advanced as docling-advanced; enter its per-page price (the public catalogue does not list one)",
            });
        }

        if (gdm)
        {
            // docling and docling-advanced share the upstream model name; the billing name (BaseModel, or the
            // discovered name by default) is what tells an added pair apart. Standard and advanced must not mark
            // each other as already added.
            bool Added(DiscoveredModel m) => provider.Deployments.Any(d =>
                string.Equals(d.UpstreamModel, m.UpstreamModel ?? m.Id, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(d.BaseModel, m.BaseModel, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(d.Name, m.Id, StringComparison.OrdinalIgnoreCase)));
            for (var i = 0; i < discovered.Count; i++)
            {
                discovered[i] = discovered[i] with { AlreadyAdded = Added(discovered[i]) };
            }
        }

        return new Discovery([.. discovered.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)], listing, gdmModels);
    }

    /// <summary>Whether the provider's model list can be read at all (Azure OpenAI cannot list its deployments).</summary>
    public static bool CanList(ProviderType type) => type != ProviderType.AzureOpenAI;

    /// <summary>
    /// Reads the provider's model list only, without prices or details: what the availability check needs
    /// (docs/model-availability.md). Throws <see cref="ApiFaultException"/> with the reason when the list cannot be read.
    /// </summary>
    public static async Task<ModelListing> ListAsync(ProviderAccount provider, HttpClient http, CredentialProtector protector, bool requireHttps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return await FetchAsync(Prepare(provider, protector, requireHttps), http, ct);
    }

    /// <summary>Where and how a provider's model list is read.</summary>
    private sealed record ListCall(
        bool Anthropic, bool Gdm, bool Ollama, bool Foundry, string BaseUrl, Uri ListUri, Func<HttpMethod, Uri, HttpRequestMessage> CreateRequest);

    private static ListCall Prepare(ProviderAccount provider, CredentialProtector protector, bool requireHttps)
    {
        ArgumentNullException.ThrowIfNull(protector);
        if (!CanList(provider.Type))
        {
            throw new ApiFaultException(400, "Azure OpenAI cannot list deployments through its API. Add the models manually.");
        }

        var anthropic = provider.Type == ProviderType.Anthropic;
        var gdm = provider.Type == ProviderType.Gdm;
        var ollama = provider.Type is ProviderType.Ollama or ProviderType.OllamaCloud;
        // Foundry's /openai/v1/models lists every model the resource could deploy; the project API lists the deployments.
        // Claude on Foundry is an Anthropic provider (…services.ai.azure.com/anthropic/v1) listed from the same project API.
        var foundry = provider.Type == ProviderType.AzureAIFoundry || (anthropic && FoundryEndpoint.IsFoundryHost(provider.BaseUrl));
        // Ollama's OpenAI-compatible base URL ends in /v1; model listing lives on the native /api.
        var baseUrl = ollama ? WithoutVersionSegment(provider.BaseUrl) : provider.BaseUrl;
        var listUri = foundry ? FoundryDeployments(baseUrl) : Build(baseUrl, ollama ? "api/tags" : "models");
        if (anthropic && !foundry)
        {
            listUri = WithQueryParameter(listUri, "limit=1000");
        }
        if (!ProviderTransport.IsPermitted(listUri, requireHttps))
        {
            throw new ApiFaultException(400, "The provider's address must use https.");
        }
        var credential = protector.Unprotect(provider.EncryptedCredential);

        HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
        {
            var request = new HttpRequestMessage(method, uri);
            if (foundry && provider.AuthMode == ProviderAuthMode.XApiKeyHeader)
            {
                // Claude on Foundry takes x-api-key or api-key; the project API only api-key.
                request.Headers.TryAddWithoutValidation("api-key", credential);
                return request;
            }
            ProviderAuth.Apply(request, provider, credential);
            return request;
        }

        return new ListCall(anthropic, gdm, ollama, foundry, baseUrl, listUri, CreateRequest);
    }

    /// <summary>One read of the list (all Foundry pages), within <see cref="Timeout"/>.</summary>
    private static async Task<ModelListing> FetchAsync(ListCall call, HttpClient http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        async Task<JsonNode?> GetAsync(Uri uri)
        {
            using var request = call.CreateRequest(HttpMethod.Get, uri);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var hint = ((int)response.StatusCode, call.Foundry) switch
                {
                    (401 or 403, true) => "Check that the API key belongs to the Foundry resource and allows the project API.",
                    (401 or 403, false) => "Check the API key.",
                    (404, true) => FoundryEndpoint.ProjectName(call.BaseUrl) is null
                        ? "Use the project address from the Foundry portal (https://<resource>.services.ai.azure.com/api/projects/<project>) as the base URL, so the models can be listed."
                        : "Check the project name in the base URL (https://<resource>.services.ai.azure.com/api/projects/<project>).",
                    _ => "Check the address and the authentication method.",
                };
                throw new ApiFaultException(502, $"The provider answered {(int)response.StatusCode}. {hint}");
            }
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        }

        JsonNode? body;
        var complete = true;
        try
        {
            body = await GetAsync(call.ListUri);
            // Anthropic pages its list; one page of 1000 holds every model today, but a list that says it has more is partial.
            if (body is JsonObject first && first["has_more"] is JsonValue more && more.TryGetValue<bool>(out var hasMore) && hasMore)
            {
                complete = false;
            }
            if (call.Foundry)
            {
                (body, var allPages) = await FoundryAllPagesAsync(body, GetAsync, call.ListUri);
                complete &= allPages;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiFaultException(504, "The provider did not answer in time.");
        }
        catch (HttpRequestException)
        {
            throw new ApiFaultException(502, "Could not connect to the provider. Check the address.");
        }
        catch (System.Text.Json.JsonException)
        {
            throw new ApiFaultException(502, "The provider returned an unexpected answer and does not seem to have a model list.");
        }

        var items = body switch
        {
            JsonArray array => array,
            JsonObject obj => (obj["data"] ?? obj["models"] ?? obj["value"]) as JsonArray,
            _ => null,
        } ?? throw new ApiFaultException(502, "The provider returned no model list.");
        return new ModelListing(items, complete);
    }

    /// <summary><paramref name="path"/> after the base URL's path; a query string on the base URL (Azure's api-version) is kept.</summary>
    private static Uri Build(string baseUrl, string path)
    {
        try
        {
            return ProviderTransport.BuildUri(baseUrl, path);
        }
        catch (UriFormatException)
        {
            throw new ApiFaultException(400, "The provider's address is invalid.");
        }
    }

    private static Uri FoundryDeployments(string baseUrl)
    {
        try
        {
            return FoundryEndpoint.DeploymentsUri(baseUrl);
        }
        catch (UriFormatException)
        {
            throw new ApiFaultException(400, "The provider's address is invalid.");
        }
    }

    /// <summary>
    /// The project API pages its deployments (<c>value</c>, <c>nextLink</c>); returns them as one <c>value</c> array.
    /// Only links on the same host are followed, so the credential never leaves the resource.
    /// </summary>
    private static async Task<(JsonNode? Body, bool Complete)> FoundryAllPagesAsync(JsonNode? first, Func<Uri, Task<JsonNode?>> get, Uri listUri)
    {
        const int MaxPages = 20;
        var page = first;
        var all = new JsonArray();
        var complete = false;
        for (var i = 0; i < MaxPages && page is JsonObject obj && obj["value"] is JsonArray value; i++)
        {
            foreach (var item in value.ToArray())
            {
                value.Remove(item);
                all.Add(item);
            }
            if (Text(obj, "nextLink") is not { Length: > 0 } next)
            {
                complete = true;
                break;
            }
            if (!Uri.TryCreate(listUri, next, out var nextUri) ||
                !string.Equals(nextUri.Host, listUri.Host, StringComparison.OrdinalIgnoreCase) || nextUri.Scheme != listUri.Scheme)
            {
                break;
            }
            page = await get(nextUri);
        }
        return first is JsonObject ? (new JsonObject { ["value"] = all }, complete) : (first, true);
    }

    /// <summary>Claude deployments are served by Foundry's Anthropic API, every other model by its OpenAI v1 API.</summary>
    private static bool IsAnthropic(JsonObject deployment) =>
        string.Equals(Text(deployment, "modelPublisher"), "Anthropic", StringComparison.OrdinalIgnoreCase) ||
        (Text(deployment, "modelName") ?? string.Empty).StartsWith("claude", StringComparison.OrdinalIgnoreCase);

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

    /// <summary>
    /// A Foundry deployment: requests name the deployment, so it is the model id; the model behind it decides the kind,
    /// and its model, version and SKU find the Azure list price. The SKU suggests where it processes data
    /// (<see cref="SuggestedResidency"/>), and its publisher where a reranker is called.
    /// </summary>
    private static DiscoveredModel? MapDeployment(JsonObject item, HashSet<string> existing, IReadOnlyList<AzurePriceMeter> meters, DataResidency providerResidency)
    {
        var name = Text(item, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var model = Text(item, "modelName") ?? name;
        var capabilities = item["capabilities"] is JsonObject caps
            ? caps.Where(c => c.Value is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && bool.TryParse(s, out var p) && p))
                .Select(c => c.Key.Replace('_', ' ').ToLowerInvariant())
                .ToArray()
            : [];
        var mapped = Map(new JsonObject { ["id"] = model }, existing)!;
        var embedding = mapped.Kind == ModelKind.Embedding || capabilities.Any(c => c.Contains("embed", StringComparison.Ordinal));
        var rerank = mapped.Kind == ModelKind.Rerank || capabilities.Any(c => c.Contains("rerank", StringComparison.Ordinal));
        var version = Text(item, "modelVersion");
        var skuName = item["sku"] is JsonObject sku ? Text(sku, "name") : null;
        var suggestion = AzurePriceMatcher.Suggest(meters, model, version, skuName);
        var display = string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ? name : $"{name} ({model})";
        return mapped with
        {
            Id = name,
            DisplayName = version is { Length: > 0 } ? $"{display}, version {version}" : display,
            Kind = rerank ? ModelKind.Rerank : embedding && mapped.Kind == ModelKind.Chat ? ModelKind.Embedding : mapped.Kind,
            Features = [.. capabilities.Where(c => !c.Contains("completion", StringComparison.Ordinal) && !c.Contains("embed", StringComparison.Ordinal)
                    && !c.Contains("rerank", StringComparison.Ordinal))
                .Select(Normalize).Distinct().Order()],
            AlreadyAdded = existing.Contains(name),
            Price = suggestion?.Price,
            PriceSource = suggestion is { } s ? $"Azure list price: {string.Join(", ", s.Meters)}" : null,
            BaseModel = model,
            Publisher = Text(item, "modelPublisher") is { Length: > 0 } publisher ? publisher : null,
            Residency = SuggestedResidency(skuName, providerResidency),
        };
    }

    /// <summary>The base URL without a trailing <c>/v1</c> path segment (its query string is kept).</summary>
    private static string WithoutVersionSegment(string baseUrl)
    {
        var queryStart = baseUrl.IndexOf('?', StringComparison.Ordinal);
        var path = (queryStart < 0 ? baseUrl : baseUrl[..queryStart]).TrimEnd('/');
        var query = queryStart < 0 ? string.Empty : baseUrl[queryStart..];
        return (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path) + query;
    }

    private static Uri WithQueryParameter(Uri uri, string parameter) =>
        new UriBuilder(uri) { Query = uri.Query.Length > 1 ? uri.Query[1..] + "&" + parameter : parameter }.Uri;

    /// <summary>Best effort: <c>/api/show</c> reports capabilities and context length per Ollama model.</summary>
    private static async Task EnrichOllamaAsync(
        JsonArray items, HttpClient http, Func<HttpMethod, Uri, HttpRequestMessage> create, Uri showUri, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(8);
        await Task.WhenAll(items.OfType<JsonObject>().Select(async item =>
        {
            var name = Text(item, "model") ?? Text(item, "name");
            if (name is null)
            {
                return;
            }
            await gate.WaitAsync(ct);
            try
            {
                using var request = create(HttpMethod.Post, showUri);
                request.Content = JsonContent.Create(new { model = name });
                using var response = await http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode || JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) is not JsonObject show)
                {
                    return;
                }
                if (show["capabilities"] is JsonArray caps)
                {
                    item["ollama_capabilities"] = caps.DeepClone();
                }
                if (show["model_info"] is JsonObject info)
                {
                    foreach (var (key, value) in info)
                    {
                        if (key.EndsWith(".context_length", StringComparison.Ordinal) && value is JsonValue v && v.TryGetValue<long>(out var l))
                        {
                            item["context_length"] = l;
                            break;
                        }
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                // Details are optional; the model is still listed.
            }
            finally
            {
                gate.Release();
            }
        }));
    }

    private static string Normalize(string feature) => feature.Trim().ToLowerInvariant() switch
    {
        "image" or "image output" or "image generation" => "image generation",
        "image input" or "images" or "vision" => "vision",
        "tool use" or "tool calling" or "tools" => "tools",
        "reasoning" or "thinking" => "thinking",
        var other => other,
    };

    private static string[] OllamaCapabilities(JsonObject item) =>
        item["ollama_capabilities"] is JsonArray a
            ? [.. a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>()]
            : [];

    private static DiscoveredModel? Map(JsonObject item, HashSet<string> existing)
    {
        var id = Text(item, "id") ?? Text(item, "model") ?? Text(item, "name");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var ollamaCaps = OllamaCapabilities(item);
        var kind = RerankModel().IsMatch(id) ? ModelKind.Rerank
            : ImageModel().IsMatch(id) ? ModelKind.Image
            : TranscriptionModel().IsMatch(id) ? ModelKind.Transcription
            : SpeechTranslationModel().IsMatch(id) ? ModelKind.SpeechTranslation
            : RealtimeModel().IsMatch(id) ? ModelKind.Realtime
            : id.Contains("embed", StringComparison.OrdinalIgnoreCase) || ollamaCaps.Contains("embedding") ? ModelKind.Embedding
            : ModelKind.Chat;
        var context = Number(item, "context_length") ?? Number(item, "max_input_tokens") ?? Number(item, "context_window");
        return new DiscoveredModel(
            id,
            Text(item, "display_name") ?? id,
            kind,
            ReasoningModel().IsMatch(id) ? ParameterProfile.OpenAIReasoning : ParameterProfile.Standard,
            context is > 0 and <= int.MaxValue ? (int)context : null,
            Features(item),
            Price(item),
            existing.Contains(id),
            RetiresOn: ModelListing.RetiresOn(item));
    }

    /// <summary>
    /// A GDM model. The authenticated list gives only the id; the public catalogue gives the type and context. A public
    /// price is used only when an administrator chose the SEK/USD rate (the fixed <c>Admin:GdmSekPerUsd</c>, or Riksbanken's
    /// for a provider with <c>riksbankExchangeRate</c>), and only in a unit Fors models.
    /// </summary>
    private static DiscoveredModel? MapGdm(JsonObject item, HashSet<string> existing, GdmCatalog? catalog, GdmExchangeRate? rate, bool riksbank)
    {
        if (Map(item, existing) is not { } mapped)
        {
            return null;
        }

        var listed = catalog?.Find(mapped.Id);
        var price = listed is not null && rate is not null ? GdmPriceConverter.ToDiscoveredPrice(listed.Price, rate.SekPerUsd) : null;
        var priceSource = listed is null ? null
            : rate is null && riksbank ? "GDM public list price is in SEK, and Riksbanken's rate is not available yet; enter the price or try again later"
            : rate is null ? "GDM public list price is in SEK; set Admin:GdmSekPerUsd or turn on Riksbanken's rate for the provider to use it"
            : price is null ? "GDM's public price has no unit Fors stores; enter the price in the model"
            : $"GDM public list: gdm/{mapped.Id}{rate.SourceSuffix}";
        var features = listed is null ? mapped.Features : GdmPriceConverter.Features(listed.Types).Distinct().Order().ToArray();
        var advanced = string.Equals(mapped.Id, GdmModelKinds.AdvancedDocument, StringComparison.OrdinalIgnoreCase);
        return mapped with
        {
            Kind = listed?.Kind ?? GdmModelKinds.FromId(mapped.Id) ?? mapped.Kind,
            ContextWindow = listed?.ContextWindow ?? mapped.ContextWindow,
            Price = price,
            PriceSource = priceSource,
            Description = listed?.Description ?? mapped.Description,
            Features = features.Length > 0 ? features : mapped.Features,
            BaseModel = advanced ? GdmModelKinds.AdvancedDocument : null,
            UpstreamModel = advanced ? "docling" : null,
            RetiresOn = ModelListing.Day(listed?.RetiresAt),
        };
    }

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long? Number(JsonObject o, string key) => o[key] switch
    {
        JsonValue v when v.TryGetValue<long>(out var l) => l,
        JsonValue v when v.TryGetValue<string>(out var s) && long.TryParse(s, CultureInfo.InvariantCulture, out var l) => l,
        _ => null,
    };

    /// <summary>Anthropic-style <c>capabilities</c> flags and OpenRouter-style <c>architecture.input_modalities</c>.</summary>
    private static string[] Features(JsonObject item)
    {
        var features = new List<string>(OllamaCapabilities(item).Where(c => c is not "completion"));
        if (item["capabilities"] is JsonObject caps)
        {
            foreach (var (name, value) in caps)
            {
                if (value is JsonObject flag && flag["supported"] is JsonValue s && s.TryGetValue<bool>(out var on) && on)
                {
                    features.Add(name.Replace('_', ' '));
                }
            }
        }
        if (item["architecture"]?["input_modalities"] is JsonArray modalities)
        {
            features.AddRange(modalities.OfType<JsonValue>()
                .Select(m => m.TryGetValue<string>(out var s) ? s : null)
                .Where(m => m is not null and not "text")
                .Select(m => $"{m} input"));
        }
        return [.. features.Select(Normalize).Where(f => f is not ("completion" or "insert")).Distinct().Order()];
    }

    /// <summary>What the provider did not report, from the models.dev list.</summary>
    private static DiscoveredModel Enrich(DiscoveredModel m, ListModel listed) => m with
    {
        Price = m.Price ?? (listed.Price is { } p
            ? new DiscoveredPrice(p.Input, p.CacheRead ?? p.Input, p.Output, p.AudioInput ?? 0, p.AudioOutput ?? 0,
                CacheWriteInputPerMillionUsd: p.CacheWrite, AudioPerMinuteUsd: p.AudioPerMinute ?? 0, PerPageUsd: p.PerPage ?? 0,
                PerMegapixelUsd: p.PerMegapixel ?? 0)
            : null),
        PriceSource = m.Price is null && listed.Price is not null ? $"models.dev list price: {listed.Key}" : m.PriceSource,
        Features = m.Features.Length > 0 ? m.Features : listed.Features,
        ContextWindow = m.ContextWindow ?? listed.ContextWindow,
        Description = m.Description ?? listed.Description,
    };

    /// <summary>OpenRouter-style pricing is USD per token as strings; convert to USD per million tokens.</summary>
    private static DiscoveredPrice? Price(JsonObject item)
    {
        if (item["pricing"] is not JsonObject pricing)
        {
            return null;
        }
        decimal? PerMillion(string key) =>
            pricing[key] is JsonValue v && v.TryGetValue<string>(out var s) && decimal.TryParse(s, CultureInfo.InvariantCulture, out var d)
                ? Math.Round(d * 1_000_000m, 4)
                : null;
        var input = PerMillion("prompt");
        var output = PerMillion("completion");
        return input is null || output is null
            ? null
            : new DiscoveredPrice(input.Value, PerMillion("input_cache_read") ?? input.Value, output.Value);
    }
}

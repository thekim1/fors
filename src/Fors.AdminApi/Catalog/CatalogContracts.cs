using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Catalog.Pricing;
using Fors.AdminApi.Common;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Providers;

namespace Fors.AdminApi.Catalog;

// Request and response bodies. The admin UI's types are generated from them (src/admin-ui/src/api/generated.ts): run
// scripts/Update-ApiTypes.ps1 after a change. A <param> comment becomes the field's comment there and in the API reference.

/// <param name="Capabilities">The endpoints an OpenAI-compatible server offers; other types serve what their API offers (ProviderTypes), so it is ignored for them. Omitted = unchanged (a new OpenAI-compatible server: chat, streaming and embeddings).</param>
/// <param name="AuthMode">Amazon Bedrock: Bearer (a Bedrock API key) or AwsAccessKey. Vertex AI: GoogleServiceAccount. Gemini: Bearer. Other types: any of the rest.</param>
/// <param name="Credential">Write-only. On update: omitted/null = unchanged, "" = remove. AwsAccessKey: ACCESS_KEY_ID:SECRET_ACCESS_KEY, with :SESSION_TOKEN after it for temporary credentials. GoogleServiceAccount: the content of the service account's JSON key file.</param>
/// <param name="AutoUpdatePrices">The provider's models follow the models.dev list price (each model can opt out). Omitted = unchanged (a new provider: on).</param>
/// <param name="RiksbankExchangeRate">GDM only: convert its SEK list prices at Riksbanken's latest rate instead of Admin:GdmSekPerUsd. Omitted = unchanged (a new provider: off).</param>
/// <param name="DisableUnlistedModels">The daily check disables models the provider no longer lists (docs/model-availability.md). Omitted = unchanged (a new provider: off).</param>
public sealed record ProviderRequest(
    [property: Required, StringLength(100), RegularExpression(@"[a-z0-9][a-z0-9-]*", ErrorMessage = "Use only lower case letters, digits and hyphens, and start with a letter or a digit.")] string Name,
    [property: Required, StringLength(500)] string BaseUrl,
    [property: EnumDataType(typeof(ProviderType))] ProviderType Type,
    [property: EnumDataType(typeof(ProviderAuthMode))] ProviderAuthMode AuthMode,
    [property: EnumDataType(typeof(DataResidency))] DataResidency Residency,
    [property: MaxLength(16)] ProviderCapabilities[]? Capabilities,
    [property: Range(1, 900)] int TimeoutSeconds = 120,
    bool IsEnabled = true,
    [property: StringLength(200)] string? DisplayName = null,
    [property: StringLength(10_000), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Credential = null,
    bool? AutoUpdatePrices = null,
    bool? RiksbankExchangeRate = null,
    bool? DisableUnlistedModels = null) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Fragment) || (uri.Scheme == "http" && Residency != DataResidency.OnPrem))
        {
            yield return new ValidationResult("Enter an HTTPS address without credentials or a fragment. HTTP is only allowed for on-prem.", [nameof(BaseUrl)]);
        }
        else if (HasSecretParameter(uri.Query))
        {
            // Query parameters such as api-version are fine; credentials belong in the encrypted credential field.
            yield return new ValidationResult("The query string must not contain keys or tokens. Give them as the credential instead.", [nameof(BaseUrl)]);
        }
        else if (ProviderViews.AddressProblem(Type, AuthMode, BaseUrl) is { } problem)
        {
            yield return new ValidationResult(problem, [nameof(BaseUrl)]);
        }
        if (!ProviderTypes.AuthModes(Type).Contains(AuthMode))
        {
            yield return new ValidationResult(Type switch
            {
                ProviderType.AmazonBedrock => "Amazon Bedrock takes an API key (Bearer) or an AWS access key.",
                ProviderType.VertexAI => "Vertex AI takes the key of a Google Cloud service account.",
                ProviderType.Gemini => "The Gemini API takes an API key (Bearer).",
                _ => "Only Amazon Bedrock takes an AWS access key, and only Vertex AI a Google Cloud service account.",
            }, [nameof(AuthMode)]);
        }
        if (Type == ProviderType.OpenAICompatible && Capabilities is { Length: 0 })
        {
            yield return new ValidationResult("Choose at least one endpoint the server offers.", [nameof(Capabilities)]);
        }
        if (Capabilities?.Any(c => !Enum.IsDefined(c) || c == ProviderCapabilities.None) == true)
        {
            yield return new ValidationResult("The property is invalid.", [nameof(Capabilities)]);
        }
    }

    internal static bool HasSecretParameter(string query) =>
        query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Uri.UnescapeDataString(p.Split('=')[0]).ToLowerInvariant())
            .Any(name => name.Contains("key", StringComparison.Ordinal) || name.Contains("token", StringComparison.Ordinal) ||
                         name.Contains("secret", StringComparison.Ordinal) || name.Contains("password", StringComparison.Ordinal) ||
                         name.Contains("auth", StringComparison.Ordinal) || name is "sig" or "code");
}

/// <param name="EffectiveFrom">Optional, defaults to now.</param>
/// <param name="AudioPerMinuteUsd">Speech-to-text models billed by duration (Whisper). Omitted = 0.</param>
/// <param name="AudioInputPerMillionUsd">Audio tokens of realtime and gpt-4o-transcribe models. Omitted = 0 (billed as text tokens).</param>
/// <param name="PerImageUsd">Image models billed per picture (DALL·E, FLUX). Omitted = 0 (token-billed models such as gpt-image-1 use the token prices).</param>
/// <param name="CacheWriteInputPerMillionUsd">Prompt-cache writes (Anthropic: 1.25x input). Omitted = null (billed at the input price).</param>
/// <param name="PerPageUsd">Document models billed per converted page (GDM docling). Omitted = 0.</param>
/// <param name="PerMegapixelUsd">Image models billed per megapixel (GDM FLUX). Omitted = 0.</param>
public sealed record PriceRequest(
    [property: Range(typeof(decimal), "0", "1000000")] decimal InputPerMillionUsd,
    [property: Range(typeof(decimal), "0", "1000000")] decimal CachedInputPerMillionUsd,
    [property: Range(typeof(decimal), "0", "1000000")] decimal OutputPerMillionUsd,
    DateTimeOffset? EffectiveFrom = null,
    [property: Range(typeof(decimal), "0", "1000000")] decimal AudioPerMinuteUsd = 0,
    [property: Range(typeof(decimal), "0", "1000000")] decimal AudioInputPerMillionUsd = 0,
    [property: Range(typeof(decimal), "0", "1000000")] decimal AudioOutputPerMillionUsd = 0,
    [property: Range(typeof(decimal), "0", "1000000")] decimal PerImageUsd = 0,
    [property: Range(typeof(decimal), "0", "1000000")] decimal? CacheWriteInputPerMillionUsd = null,
    [property: Range(typeof(decimal), "0", "1000000")] decimal PerPageUsd = 0,
    [property: Range(typeof(decimal), "0", "1000000")] decimal PerMegapixelUsd = 0) : AdminRequest
{
    public PriceRates ToRates() => new(
        InputPerMillionUsd, CachedInputPerMillionUsd, OutputPerMillionUsd, AudioInputPerMillionUsd, AudioOutputPerMillionUsd, PerImageUsd,
        CacheWriteInputPerMillionUsd, AudioPerMinuteUsd, PerPageUsd, PerMegapixelUsd);

    /// <summary>The request that adds <paramref name="price"/> again (the configuration export).</summary>
    public static PriceRequest Of(ModelPrice price) => new(
        price.InputPerMillionUsd, price.CachedInputPerMillionUsd, price.OutputPerMillionUsd, price.EffectiveFrom, price.AudioPerMinuteUsd,
        price.AudioInputPerMillionUsd, price.AudioOutputPerMillionUsd, price.PerImageUsd, price.CacheWriteInputPerMillionUsd,
        price.PerPageUsd, price.PerMegapixelUsd);
}

/// <param name="AutoUpdatePrice">The price follows the models.dev list price when the model is listed. Omitted = unchanged (a new model: on).</param>
/// <param name="Description">Omitted = unchanged; empty removes it.</param>
/// <param name="BaseModel">The model behind an Azure deployment (gpt-4.1 behind prod-chat) or an Amazon Bedrock ARN (anthropic.claude-opus-5-5). Omitted = unchanged; empty removes it.</param>
/// <param name="Residency">Where the deployment processes data when it differs from its provider. Null or omitted = the provider's (like ContextWindow, a PUT replaces it).</param>
/// <param name="Publisher">The publisher of the model behind a Foundry deployment (Cohere), set by discovery. Omitted = unchanged; empty removes it.</param>
/// <param name="RequestBaseUrl">A Foundry rerank deployment's request base URL, when the one derived from the publisher is wrong. Omitted = unchanged; empty removes it (the derived one is used).</param>
/// <param name="RequestAuthMode">How a Foundry rerank deployment sends the provider's credential. Null or omitted = as the provider does (a PUT replaces it).</param>
/// <param name="MaxOutputTokens">The most output tokens one answer can have, handed out on /v1/models. Null or omitted = not known (like ContextWindow, a PUT replaces it); at most the context window.</param>
/// <param name="RetiresOn">The retirement date an admin sets (yyyy-MM-dd), which wins over the provider's. Omitted = unchanged; empty removes it.</param>
/// <param name="ProviderRetiresOn">For a new model only: the retirement date discovery found, which the daily check then keeps up to date.</param>
/// <param name="ConfirmSharedName">The admin knows that another provider has a model of this name, so clients must name the provider from now on (ModelReferenceService.ShareNameAsync). Without it such a name is answered 409 with code model_name_shared.</param>
public sealed record ModelRequest(
    Guid ProviderId,
    [property: Required, StringLength(200)] string Name,
    [property: Required, StringLength(200)] string UpstreamModel,
    [property: EnumDataType(typeof(ModelKind))] ModelKind Kind,
    [property: EnumDataType(typeof(ParameterProfile))] ParameterProfile ParameterProfile,
    [property: Range(1, int.MaxValue)] int? ContextWindow = null,
    bool IsEnabled = true,
    PriceRequest? Price = null,
    [property: MaxLength(20)] string[]? Features = null,
    bool? AutoUpdatePrice = null,
    [property: StringLength(1000)] string? Description = null,
    [property: StringLength(200)] string? BaseModel = null,
    [property: EnumDataType(typeof(DataResidency))] DataResidency? Residency = null,
    [property: StringLength(100)] string? Publisher = null,
    [property: StringLength(500)] string? RequestBaseUrl = null,
    [property: EnumDataType(typeof(ProviderAuthMode))] ProviderAuthMode? RequestAuthMode = null,
    [property: Range(1, int.MaxValue)] int? MaxOutputTokens = null,
    string? RetiresOn = null,
    DateOnly? ProviderRetiresOn = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool ConfirmSharedName = false) : EditRequest, IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MaxOutputTokens is { } output && ContextWindow is { } window && output > window)
        {
            yield return new ValidationResult("The output limit cannot be larger than the context window.", [nameof(MaxOutputTokens)]);
        }

        if (!string.IsNullOrWhiteSpace(RetiresOn) && ParseDate(RetiresOn) is null)
        {
            yield return new ValidationResult("Enter a date as YYYY-MM-DD.", [nameof(RetiresOn)]);
        }

        if (RequestAuthMode is { } authMode && !ProviderTypes.AuthModes(ProviderType.AzureAIFoundry).Contains(authMode))
        {
            yield return new ValidationResult("A Foundry reranker takes the provider's API key.", [nameof(RequestAuthMode)]);
        }

        if (string.IsNullOrWhiteSpace(RequestBaseUrl))
        {
            yield break;
        }

        if (!Uri.TryCreate(RequestBaseUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            yield return new ValidationResult("Enter an absolute address without credentials or a fragment.", [nameof(RequestBaseUrl)]);
        }
        else if (ProviderRequest.HasSecretParameter(uri.Query))
        {
            yield return new ValidationResult("The query string must not contain keys or tokens. The provider's credential is sent.", [nameof(RequestBaseUrl)]);
        }
    }

    internal const string DateFormat = "yyyy-MM-dd";

    internal static DateOnly? ParseDate(string text) =>
        DateOnly.TryParseExact(text.Trim(), DateFormat, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date : null;
}

/// <summary>Limits of route aliases, shared by the API and the configuration document.</summary>
public static class RouteLimits
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MaxTargets = 100;
    public const int MaxPriority = 1000;
    public const int MaxWeight = 1_000_000;
}

public sealed record TargetRequest(Guid ModelId, [property: Range(0, RouteLimits.MaxPriority)] int Priority, [property: Range(1, RouteLimits.MaxWeight)] int Weight) : AdminRequest;

public sealed record RouteRequest(
    [property: Required, StringLength(RouteLimits.MaxNameLength)] string Name,
    [property: EnumDataType(typeof(ModelKind))] ModelKind Kind,
    [property: Required, MinLength(1), MaxLength(RouteLimits.MaxTargets)] TargetRequest[] Targets,
    [property: StringLength(RouteLimits.MaxDescriptionLength)] string? Description = null,
    bool IsEnabled = true) : EditRequest;

public sealed record DrainRequest(bool Drained) : AdminRequest;

/// <param name="AutoUpdatePrices">The provider's models follow the models.dev list price (each model can opt out).</param>
/// <param name="PriceList">The models.dev provider its models are looked up in; null when it has none (every price is set by hand).</param>
/// <param name="RiksbankExchangeRate">GDM only: SEK list prices are converted at Riksbanken's latest SEK/USD rate instead of Admin:GdmSekPerUsd.</param>
/// <param name="DisableUnlistedModels">The daily check disables models the provider no longer lists when their routes keep a working target (docs/model-availability.md).</param>
/// <param name="ModelsCheckedAt">When the provider's model list was last read completely; null before the first check.</param>
/// <param name="ModelsCheckError">Why the last attempt to read the model list failed; null after a complete listing.</param>
/// <param name="UnlistedCount">Models the provider no longer lists, acknowledged ones not counted.</param>
public sealed record ProviderDto(
    Guid Id, string Name, string? DisplayName, ProviderType Type, string BaseUrl, ProviderAuthMode AuthMode, bool HasCredential,
    DataResidency Residency, ProviderCapabilities[] Capabilities, bool IsEnabled, bool IsDrained, int TimeoutSeconds, DateTimeOffset CreatedAt,
    int DeploymentCount, bool AutoUpdatePrices, string? PriceList, bool RiksbankExchangeRate = false, bool DisableUnlistedModels = false,
    DateTimeOffset? ModelsCheckedAt = null, string? ModelsCheckError = null, int UnlistedCount = 0, int Version = 0)
{
    /// <summary>
    /// The provider; <c>autoUpdatePrices</c>: its models follow the models.dev list price unless a model opts out. <c>priceList</c>:
    /// the models.dev provider its models are looked up in, null when it has none (then every price is set by an admin).
    /// <c>riksbankExchangeRate</c>: a GDM provider converts its SEK list prices at Riksbanken's latest rate.
    /// <c>disableUnlistedModels</c>, <c>modelsCheckedAt</c>, <c>modelsCheckError</c> and <c>unlistedCount</c> (models the
    /// provider no longer lists, acknowledged ones not counted): docs/model-availability.md.
    /// </summary>
    public static ProviderDto Of(ProviderAccount p) => new(
        p.Id, p.Name, p.DisplayName, p.Type, p.BaseUrl, p.AuthMode, !string.IsNullOrEmpty(p.EncryptedCredential), p.Residency,
        ProviderCatalogService.Capabilities(p.SupportedCapabilities), p.IsEnabled, p.IsDrained, p.TimeoutSeconds, p.CreatedAt, p.Deployments.Count,
        p.AutoUpdatePrices, ModelList.ProviderId(p), p.RiksbankExchangeRate, p.DisableUnlistedModels, p.ModelsCheckedAt, p.ModelsCheckError,
        p.Deployments.Count(d => d.IsUnlisted), p.Version);
}

/// <summary>The price; <c>source</c> is where it came from (e.g. <c>models.dev anthropic/claude-opus-4-5</c>), null when an admin entered it.</summary>
public sealed record PriceDto : PriceRates
{
    private PriceDto(PriceRates rates, DateTimeOffset effectiveFrom, string? source) : base(rates) => (EffectiveFrom, Source) = (effectiveFrom, source);

    public DateTimeOffset EffectiveFrom { get; }
    public string? Source { get; }

    public static PriceDto Of(ModelPrice p) => new(p.Rates(), p.EffectiveFrom, p.Source);
}

/// <param name="PublicName">What clients call the model: its name, or provider/name when another provider has a model of the same name.</param>
/// <param name="Description">What the model is good for, shown in the catalogue; filled from models.dev when empty.</param>
/// <param name="AutoUpdatePrice">The price follows the models.dev list price when the model is listed and its provider allows it.</param>
/// <param name="PriceMode">List: follows the models.dev price (no prices by hand). Unlisted: not in models.dev, priced by hand until it is. Manual: automatic prices are off for the model, its provider or the gateway.</param>
/// <param name="PriceListKey">The model's models.dev entry (provider/model); null when it has none.</param>
/// <param name="BaseModel">The model behind an Azure deployment (gpt-4.1 behind prod-chat) or an Amazon Bedrock ARN; null when upstreamModel is the model.</param>
/// <param name="ResidencyOverride">Where the model processes data when it differs from its provider; null = the provider's. <c>residency</c> is the one in effect.</param>
/// <param name="Publisher">The publisher of the model behind a Foundry deployment (Cohere), from discovery.</param>
/// <param name="RequestBaseUrl">A Foundry reranker's request base URL as set; null = derived from the publisher.</param>
/// <param name="RequestAuthMode">How a Foundry reranker sends the provider's credential; null = as the provider does.</param>
/// <param name="RerankBaseUrl">Where a Foundry reranker is called (the gateway appends /rerank); null when it has no address or is not one.</param>
/// <param name="MaxOutputTokens">The most output tokens one answer can have; null = not known. At most the context window.</param>
/// <param name="UnlistedSince">Since when the provider no longer lists the model; null while it does (docs/model-availability.md).</param>
/// <param name="UnlistedAcknowledged">An admin keeps the unlisted model as it is.</param>
/// <param name="RetiresOn">The retirement date in effect, yyyy-mm-dd: the admin's, else the provider's; null without one.</param>
/// <param name="RetiresOnOverride">The retirement date an admin set; null = the provider's applies.</param>
/// <param name="ProviderRetiresOn">The retirement date the provider publishes.</param>
public sealed record ModelDto(
    Guid Id, Guid ProviderId, string? ProviderName, DataResidency? Residency, string Name, string UpstreamModel, ModelKind Kind,
    ParameterProfile ParameterProfile, int? ContextWindow, bool IsEnabled, string[] Features, PriceDto? CurrentPrice, string PublicName,
    string? Description, bool AutoUpdatePrice, PriceMode PriceMode, string? PriceListKey, string? BaseModel,
    DataResidency? ResidencyOverride = null, string? Publisher = null, string? RequestBaseUrl = null, ProviderAuthMode? RequestAuthMode = null,
    string? RerankBaseUrl = null, int? MaxOutputTokens = null, DateTimeOffset? UnlistedSince = null, bool UnlistedAcknowledged = false,
    DateOnly? RetiresOn = null, DateOnly? RetiresOnOverride = null, DateOnly? ProviderRetiresOn = null, int Version = 0)
{
    /// <summary>
    /// The model; <c>publicName</c> is what clients call it: its name, or provider/name when another provider has the same name.
    /// <c>priceMode</c>: <c>List</c> follows the models.dev price of <c>priceListKey</c> (admins cannot add prices),
    /// <c>Unlisted</c> is not in the list (admins set the price until it is), <c>Manual</c> has automatic prices turned off for
    /// the model, its provider or the gateway, or is an Azure deployment (priced by Azure's list; the models.dev price only
    /// fills a missing one). <c>priceListKey</c> is the model's models.dev entry, null when it has none. <c>baseModel</c>: the
    /// model behind an Azure deployment. <c>residency</c> is where the model processes data: <c>residencyOverride</c>, its own,
    /// else its provider's. <c>publisher</c>, <c>requestBaseUrl</c> and <c>requestAuthMode</c> are stored as set;
    /// <c>rerankBaseUrl</c> is where a rerank model of an Azure AI Foundry provider is called (the gateway appends
    /// <c>/rerank</c>), null when it has no address (it is then not routed) or is not such a model. <c>unlistedSince</c>: since
    /// when the provider no longer lists the model, null while it does. <c>retiresOn</c>: the retirement date, <c>retiresOnOverride</c> set by an admin, else
    /// <c>providerRetiresOn</c> (docs/model-availability.md).
    /// </summary>
    public static ModelDto Of(ModelDeployment m, DateTimeOffset now, string publicName, ModelList list, bool updatesOn) => new(
        m.Id, m.ProviderAccountId, m.ProviderAccount?.Name, m.ProviderAccount is { } provider ? m.EffectiveResidency(provider) : m.Residency,
        m.Name, m.UpstreamModel, m.Kind,
        m.ParameterProfile, m.ContextWindow, m.IsEnabled, m.Features, m.PriceAt(now) is { } p ? PriceDto.Of(p) : null, publicName,
        m.Description, m.AutoUpdatePrice, list.Mode(m, updatesOn),
        list.Find(m)?.Key, m.BaseModel, m.Residency, m.Publisher, m.RequestBaseUrl, m.RequestAuthMode,
        m.ProviderAccount is { } owner && FoundryEndpoint.IsRerank(owner, m) ? FoundryEndpoint.RerankBaseUrl(owner, m) : null, m.MaxOutputTokens,
        m.UpstreamMissingSince, m.UpstreamMissingAcknowledged, m.RetiresOn, m.RetiresOnOverride, m.UpstreamRetiresOn, m.Version);
}

public sealed record RouteDto(Guid Id, string Name, string? Description, ModelKind Kind, bool IsEnabled, RouteTargetDto[] Targets, int Version = 0)
{
    public static RouteDto Of(RouteAlias r) => new(
        r.Id, r.Name, r.Description, r.Kind, r.IsEnabled,
        [.. r.Targets.OrderBy(t => t.Priority).Select(t => new RouteTargetDto(
            t.ModelDeploymentId, t.ModelDeployment?.Name, t.ModelDeployment?.ProviderAccount?.Name,
            t.ModelDeployment is { ProviderAccount: { } provider } model ? model.EffectiveResidency(provider) : null,
            t.Priority, t.Weight, t.ModelDeployment is { ProviderAccount: not null } target ? CatalogState.Problem(target) : null))], r.Version);
}

/// <summary><c>Problem</c>: why the target gets no requests or no answer now; null when it works.</summary>
/// <param name="Problem">Why the target gets no requests or no answer now; null when it works.</param>
public sealed record RouteTargetDto(Guid ModelId, string? ModelName, string? ProviderName, DataResidency? Residency, int Priority, int Weight, TargetProblem? Problem);

public sealed record CatalogDto(string GatewayBaseUrl, IReadOnlyList<CatalogModelDto> Models, IReadOnlyList<CatalogRouteDto> Routes);

/// <param name="Capabilities">What the model's kind is called for and its provider supports.</param>
/// <param name="Price">Every rate: a model may be priced per minute, picture or page instead of per token.</param>
public sealed record CatalogModelDto(
    string Name, ModelKind Kind, DataResidency Residency, ProviderCapabilities[] Capabilities, decimal? InputUsdPerMillion, decimal? OutputUsdPerMillion,
    string? Description = null, string[]? Features = null, PriceRates? Price = null);

/// <param name="Capabilities">What the alias's kind of model is called for and a target's provider supports.</param>
/// <param name="Price">Every rate, the highest of the targets.</param>
public sealed record CatalogRouteDto(
    string Name, string? Description, ModelKind Kind, DataResidency[] Residencies, ProviderCapabilities[] Capabilities,
    decimal? InputUsdPerMillion, decimal? OutputUsdPerMillion, PriceRates? Price = null);

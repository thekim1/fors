using Fors.Domain.Providers;

namespace Fors.Domain.Entities;

public sealed class ProviderAccount : IVersioned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public int Version { get; set; }

    /// <summary>Unique slug, e.g. <c>ollama-local</c>, <c>azure-swc</c>.</summary>
    public required string Name { get; set; }

    public string? DisplayName { get; set; }
    public ProviderType Type { get; set; }

    /// <summary>Base URL including version segment, e.g. <c>https://api.openai.com/v1</c>.</summary>
    public required string BaseUrl { get; set; }

    public ProviderAuthMode AuthMode { get; set; }

    /// <summary>The longest <see cref="EncryptedCredential"/> the database keeps.</summary>
    public const int MaxEncryptedCredentialLength = 4000;

    /// <summary>Credential encrypted with ASP.NET Data Protection. Never returned by any API.</summary>
    public string? EncryptedCredential { get; set; }

    /// <summary>When a credential was last saved: a rejection from before then says nothing about the present one.</summary>
    public DateTimeOffset? CredentialChangedAt { get; set; }

    public DataResidency Residency { get; set; }
    /// <summary>
    /// The endpoints an OpenAI-compatible server offers, as the admin chose them. Other types serve what their API offers
    /// (<see cref="SupportedCapabilities"/>), whatever is stored here.
    /// </summary>
    public ProviderCapabilities Capabilities { get; set; }
    public bool IsEnabled { get; set; } = true;

    /// <summary>Operator flag: take provider out of rotation without deleting configuration.</summary>
    public bool IsDrained { get; set; }

    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>The provider's models follow the models.dev list price (each model can opt out). Off, admins set every price.</summary>
    public bool AutoUpdatePrices { get; set; } = true;

    /// <summary>
    /// GDM only: convert the provider's SEK list prices at Riksbanken's latest SEK/USD rate instead of the fixed
    /// <c>Admin:GdmSekPerUsd</c>. Off by default: the exchange rate is the adopting organisation's accounting decision.
    /// </summary>
    public bool RiksbankExchangeRate { get; set; }

    /// <summary>
    /// The nightly check disables a model this provider no longer lists, when every route and routing rule using it keeps
    /// a working target (docs/model-availability.md). Off by default: switching models off without a person deciding is
    /// the adopting organisation's policy.
    /// </summary>
    public bool DisableUnlistedModels { get; set; }

    /// <summary>When the provider's model list was last read completely (by discovery or the nightly check).</summary>
    public DateTimeOffset? ModelsCheckedAt { get; set; }

    /// <summary>Why the last attempt to read the model list failed; null after a conclusive listing.</summary>
    public string? ModelsCheckError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public List<ModelDeployment> Deployments { get; set; } = [];

    public bool IsAvailable => IsEnabled && !IsDrained;

    /// <summary>What a view was made to serve, which may be less than its type does (<see cref="View"/>); null for the provider itself.</summary>
    private ProviderCapabilities? _viewCapabilities;

    /// <summary>
    /// What the provider serves: fixed by its type (<see cref="ProviderTypes"/>), or for an OpenAI-compatible server
    /// <see cref="Capabilities"/>. A <see cref="View"/> serves what it was made for.
    /// </summary>
    public ProviderCapabilities SupportedCapabilities => _viewCapabilities ?? ProviderTypes.Capabilities(Type, Capabilities);

    public bool Supports(GatewayEndpoint endpoint) => GatewayEndpoints.Info(endpoint).IsSupportedBy(SupportedCapabilities);

    /// <summary>
    /// This provider as some of its deployments are called: the same id (so health, circuit, usage and the credential cache
    /// stay this provider's), name, credential and switches, with another API, address, authentication, capabilities or
    /// residency. The gateway gives such a view to the deployments that need it when it loads the catalogue
    /// (<see cref="ProviderViews"/>). The view has no deployments.
    /// </summary>
    public ProviderAccount View(ProviderType type, string baseUrl, ProviderAuthMode authMode, ProviderCapabilities capabilities, DataResidency residency) => new()
    {
        Id = Id,
        Name = Name,
        DisplayName = DisplayName,
        Type = type,
        BaseUrl = baseUrl,
        AuthMode = authMode,
        EncryptedCredential = EncryptedCredential,
        Residency = residency,
        Capabilities = capabilities,
        _viewCapabilities = capabilities,
        IsEnabled = IsEnabled,
        IsDrained = IsDrained,
        TimeoutSeconds = TimeoutSeconds,
        AutoUpdatePrices = AutoUpdatePrices,
        RiksbankExchangeRate = RiksbankExchangeRate,
        DisableUnlistedModels = DisableUnlistedModels,
        CreatedAt = CreatedAt,
    };
}

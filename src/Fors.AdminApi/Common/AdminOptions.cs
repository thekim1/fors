using System.ComponentModel.DataAnnotations;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Common;

/// <summary>Bound from the <c>Admin</c> configuration section.</summary>
public sealed class AdminOptions
{
    public const string SectionName = "Admin";

    /// <summary>Requests per minute per signed-in user (or client address before sign-in).</summary>
    [Range(1, 10_000)]
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>Integration API requests per minute per credential key (docs/integrations.md).</summary>
    [Range(1, 10_000)]
    public int IntegrationRequestsPerMinute { get; set; } = 60;

    /// <summary>
    /// The directory of integration presets (manifests with a <c>preset</c> title) offered when adding an integration,
    /// relative to the admin API's application directory. The image ships the repository's <c>deploy/integration-presets</c>;
    /// point it at a mounted directory for your own, or set it empty to offer none.
    /// </summary>
    public string? IntegrationPresetsPath { get; set; } = "integration-presets";

    /// <summary>
    /// Hours a session may last from sign-in, however often it is extended. After that the user signs in at the identity
    /// provider again (which also picks up role changes made there).
    /// </summary>
    [Range(1, 24)]
    public int MaxSessionHours { get; set; } = 12;

    /// <summary>
    /// The host names a sign-in may start on, separated by commas (<c>llm-admin.example.se</c>). The address the identity
    /// provider sends people back to is built from the request's Host header; with names here, a sign-in on any other host is
    /// refused. Whole names only, no <c>*</c>. Empty (default) allows every host and leaves it to the provider's registered redirect URIs.
    /// </summary>
    [RegularExpression(@"^\s*[^\s,/:*]+(\s*,\s*[^\s,/:*]+)*\s*$", ErrorMessage = "Admin:SignInHosts takes whole host names separated by commas, without https://, a port or *.")]
    public string? SignInHosts { get; set; }

    /// <summary>Whether a sign-in may start on <paramref name="host"/> (<see cref="SignInHosts"/>).</summary>
    public bool AllowsSignInOn(string host) => string.IsNullOrWhiteSpace(SignInHosts) ||
        SignInHosts.Split(',', StringSplitOptions.TrimEntries).Select(Ascii).Contains(Ascii(host), StringComparer.OrdinalIgnoreCase);

    /// <summary>One spelling of a name: the request's host arrives decoded (<c>umeå.example</c>), and a list may hold either form.</summary>
    private static string Ascii(string host)
    {
        try
        {
            return new System.Globalization.IdnMapping().GetAscii(host);
        }
        catch (ArgumentException)
        {
            return host; // not a name IDN can write; compared as it is
        }
    }

    /// <summary>
    /// How much of an admin user's address audit entries and admin security events keep: <c>Full</c> (default; an
    /// investigation needs it), <c>Truncated</c> (IPv4 /24, IPv6 /48) or <c>None</c>.
    /// </summary>
    public SourceAddressMode AuditSourceAddress { get; set; } = SourceAddressMode.Full;

    /// <summary>The Azure region (<c>armRegionName</c>) whose list prices are suggested for Azure AI Foundry deployments.</summary>
    [RegularExpression("^[a-z0-9]{2,40}$")]
    public string AzurePriceRegion { get; set; } = "swedencentral";

    /// <summary>
    /// Where model list prices are read, once a day: models.dev's <c>api.json</c> or a copy of it (for an admin API without
    /// internet access). Empty turns list prices off.
    /// </summary>
    [RegularExpression("^https?://.+")]
    public string? PriceListUrl { get; set; } = "https://models.dev/api.json";

    /// <summary>
    /// Add a changed list price to the price history of every model whose price is not locked, once a day. Off, list prices are
    /// only suggested when models are discovered.
    /// </summary>
    public bool AutoUpdatePrices { get; set; } = true;

    /// <summary>
    /// GDM's public model catalogue (types, context windows and SEK list prices), read once a day: the JSON of
    /// <c>/api/model-status</c>, or the public page <c>https://ai.gdm.se/</c> as before. Empty turns the catalogue off;
    /// discovery still lists GDM's model ids and uses the known type map. No provider credential is sent.
    /// </summary>
    [RegularExpression("^https?://.+")]
    public string? GdmCatalogUrl { get; set; } = "https://ai.gdm.se/api/model-status";

    /// <summary>
    /// SEK per USD used to turn GDM's public list prices into the USD prices Fors stores, for example 10.5. Null leaves
    /// GDM prices manual: an exchange rate is an accounting decision, not something the gateway guesses.
    /// </summary>
    [Range(typeof(decimal), "0.000001", "1000000")]
    public decimal? GdmSekPerUsd { get; set; }

    /// <summary>
    /// Riksbanken's latest SEK per USD rate (series <c>SEKUSDPMI</c>), read at most every 12 hours and used only for GDM
    /// providers that turn on <c>riksbankExchangeRate</c>. Empty turns it off; those providers' prices then stay as they are.
    /// </summary>
    [RegularExpression("^https?://.+")]
    public string? RiksbankRateUrl { get; set; } = "https://api.riksbank.se/swea/v1/Observations/Latest/SEKUSDPMI";

    /// <summary>
    /// Read every provider's model list once a night and flag the models it no longer holds (docs/model-availability.md).
    /// Off, models are only checked when an admin runs <i>Discover models</i>.
    /// </summary>
    public bool CheckModelAvailability { get; set; } = true;

    /// <summary>How often new things that need attention are emailed, once email notifications are on in Settings; 0 never sends any.</summary>
    [Range(0, 60)]
    public int EmailNotificationMinutes { get; set; } = 5;

    /// <summary>Whether the admin API asks GitHub for the latest release, shown in Settings. Turn off where the admin API has no internet access.</summary>
    public bool CheckForReleases { get; set; } = true;

    /// <summary>The GitHub repository (<c>owner/name</c>) whose releases are checked.</summary>
    [RegularExpression("^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$")]
    public string ReleaseRepository { get; set; } = "thekim1/fors";
}

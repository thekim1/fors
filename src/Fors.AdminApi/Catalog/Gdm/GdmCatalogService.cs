using Fors.AdminApi.Common;
using Microsoft.Extensions.Options;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>
/// Downloads and caches GDM's public model catalogue (types, context windows and SEK list prices; by default the JSON
/// of <c>https://ai.gdm.se/api/model-status</c>, which needs no key) once a day. The
/// authenticated provider credential is never used for this request. A failed refresh keeps the last catalogue and is
/// retried after 30 minutes; with no catalogue at all, discovery falls back to GDM's known model ids.
/// </summary>
public sealed partial class GdmCatalogService(IHttpClientFactory clients, IOptions<AdminOptions> options, TimeProvider time, ILogger<GdmCatalogService> logger)
    : IDisposable
{
    public const string HttpClientName = "gdm-catalog";
    private const long MaxBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private GdmCatalog _catalog = GdmCatalog.Empty;
    private DateTimeOffset _expires = DateTimeOffset.MinValue;

    public bool Enabled => !string.IsNullOrWhiteSpace(options.Value.GdmCatalogUrl);

    public string? Url => options.Value.GdmCatalogUrl;

    /// <summary>SEK per USD for converting GDM's list prices; null leaves prices manual rather than guessing a rate.</summary>
    public decimal? SekPerUsd => options.Value.GdmSekPerUsd is > 0 ? options.Value.GdmSekPerUsd : null;

    public DateTimeOffset? LoadedAt { get; private set; }

    /// <summary>Why the last download failed, in words for the admin UI; null after a successful one.</summary>
    public string? LastError { get; private set; }

    public async Task<GdmCatalog> GetAsync(CancellationToken ct, bool reload = false)
    {
        if (!Enabled)
        {
            return GdmCatalog.Empty;
        }

        if (!reload && time.GetUtcNow() < _expires)
        {
            return _catalog;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (!reload && time.GetUtcNow() < _expires)
            {
                return _catalog;
            }

            try
            {
                _catalog = await LoadAsync(ct);
                LoadedAt = time.GetUtcNow();
                LastError = null;
                _expires = time.GetUtcNow() + Lifetime;
                LogLoaded(logger, _catalog.Models.Count);
            }
            catch (Exception e) when (e is HttpRequestException or GdmCatalogException ||
                                       (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                LogUnavailable(logger, e.Message);
                LastError = e switch
                {
                    HttpRequestException { StatusCode: { } status } => $"The GDM catalogue answered {(int)status}.",
                    HttpRequestException => "The GDM catalogue could not be reached.",
                    OperationCanceledException => "The GDM catalogue did not answer in time.",
                    _ => "The GDM catalogue could not be read.",
                };
                _expires = time.GetUtcNow() + RetryAfterFailure;
            }

            return _catalog;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<GdmCatalog> LoadAsync(CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var client = clients.CreateClient(HttpClientName);
        var url = new Uri(options.Value.GdmCatalogUrl!);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // No provider credential or cookie is attached. The model status API answers JSON; the public page (an older
        // setting) answers its server-rendered model data only when asked with RSC: 1.
        if (url.AbsolutePath.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.Accept.ParseAdd("application/json");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("RSC", "1");
        }
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxBytes, deadline.Token);
        return GdmCatalogParser.Parse(await response.Content.ReadAsStringAsync(deadline.Token));
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "GDM public catalogue loaded: {Count} models")]
    private static partial void LogLoaded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GDM public catalogue unavailable, keeping the last model details: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fors.AdminApi.Common;
using Microsoft.Extensions.Options;

namespace Fors.AdminApi.Catalog.Gdm;

/// <summary>
/// The SEK per USD rate a GDM provider's SEK list prices are converted at. <paramref name="Date"/> and the source are set
/// for Riksbanken's rate and null for the fixed <c>Admin:GdmSekPerUsd</c>.
/// </summary>
public sealed record GdmExchangeRate(decimal SekPerUsd, DateOnly? Date = null)
{
    /// <summary>Added to a price's source, so every converted price shows the rate it used; empty for the fixed rate.</summary>
    public string SourceSuffix => Date is { } date
        ? string.Create(CultureInfo.InvariantCulture, $" at {SekPerUsd} SEK/USD (Riksbank {date:yyyy-MM-dd})")
        : string.Empty;
}

/// <summary>Riksbanken's answer could not be used as an exchange rate.</summary>
public sealed class RiksbankRateException(string message) : Exception(message);

/// <summary>
/// Reads Riksbanken's latest SEK per USD rate (SWEA API, series <c>SEKUSDPMI</c>, no key) at most every 12 hours. It is used
/// only for GDM providers with <see cref="Fors.Domain.Entities.ProviderAccount.RiksbankExchangeRate"/> on. A rate outside
/// 1 to 100 SEK, older than 14 days or more than 20% from the last one is refused; a refused or failed read keeps the last
/// rate and is retried after 30 minutes. Without any rate those providers' prices are left as they are. Riksbanken is
/// asked only while <see cref="InUse"/>: an installation where no provider chose the rate makes no request.
/// </summary>
public sealed partial class RiksbankExchangeRateService(IHttpClientFactory clients, IOptions<AdminOptions> options, TimeProvider time, ILogger<RiksbankExchangeRateService> logger)
    : IDisposable
{
    public const string HttpClientName = "riksbank-rate";
    private const long MaxBytes = 64 * 1024;
    private const decimal MaxChange = 0.20m;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _expires = DateTimeOffset.MinValue;

    public bool Enabled => !string.IsNullOrWhiteSpace(options.Value.RiksbankRateUrl);

    /// <summary>A GDM provider uses the rate; set by the daily price update from the database and by discovery.</summary>
    public bool InUse
    {
        get => Volatile.Read(ref _inUse);
        set => Volatile.Write(ref _inUse, value);
    }

    private bool _inUse;

    public string? Url => options.Value.RiksbankRateUrl;

    /// <summary>The last accepted rate; null before the first.</summary>
    public GdmExchangeRate? Current { get; private set; }

    /// <summary>Why the last read failed or was refused, in words for the admin UI; null after a good one.</summary>
    public string? LastError { get; private set; }

    /// <summary>Marks the rate in use (a provider chose it) and returns it.</summary>
    public Task<GdmExchangeRate?> UseAsync(CancellationToken ct)
    {
        InUse = true;
        return GetAsync(ct);
    }

    public async Task<GdmExchangeRate?> GetAsync(CancellationToken ct, bool reload = false)
    {
        if (!Enabled)
        {
            return null;
        }

        if (!reload && time.GetUtcNow() < _expires)
        {
            return Current;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (!reload && time.GetUtcNow() < _expires)
            {
                return Current;
            }

            try
            {
                var rate = Validate(await LoadAsync(ct), Current, time.GetUtcNow());
                Current = rate;
                LastError = null;
                _expires = time.GetUtcNow() + Lifetime;
                LogLoaded(logger, rate.SekPerUsd, rate.Date!.Value);
            }
            catch (Exception e) when (e is HttpRequestException or RiksbankRateException ||
                                       (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                LogUnavailable(logger, e.Message);
                LastError = e switch
                {
                    HttpRequestException { StatusCode: { } status } => $"Riksbanken answered {(int)status}.",
                    HttpRequestException => "Riksbanken could not be reached.",
                    OperationCanceledException => "Riksbanken did not answer in time.",
                    _ => e.Message,
                };
                _expires = time.GetUtcNow() + RetryAfterFailure;
            }

            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<GdmExchangeRate> LoadAsync(CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var client = clients.CreateClient(HttpClientName);
        client.MaxResponseContentBufferSize = MaxBytes;
        using var request = new HttpRequestMessage(HttpMethod.Get, options.Value.RiksbankRateUrl);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(deadline.Token));
    }

    /// <summary>Reads SWEA's latest observation, <c>{ "date": "2026-12-14", "value": 10.49981 }</c>.</summary>
    public static GdmExchangeRate Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            throw new RiksbankRateException("Riksbanken's answer could not be read.");
        }

        if (root is not JsonObject obj ||
            obj["value"] is not JsonValue value || !value.TryGetValue<decimal>(out var rate) ||
            obj["date"] is not JsonValue dateValue || !dateValue.TryGetValue<string>(out var dateText) ||
            !DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new RiksbankRateException("Riksbanken's answer could not be read.");
        }

        return new GdmExchangeRate(rate, date);
    }

    /// <summary>Refuses a rate that cannot be right: out of range, stale, or a jump from the last accepted one.</summary>
    public static GdmExchangeRate Validate(GdmExchangeRate rate, GdmExchangeRate? last, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rate);
        if (rate.SekPerUsd is < 1m or > 100m)
        {
            throw new RiksbankRateException(string.Create(CultureInfo.InvariantCulture, $"Riksbanken's rate {rate.SekPerUsd} SEK/USD is out of range and was not used."));
        }

        if (rate.Date is not { } date || date.ToDateTime(TimeOnly.MinValue) < now.UtcDateTime.Date - MaxAge)
        {
            throw new RiksbankRateException(string.Create(CultureInfo.InvariantCulture, $"Riksbanken's latest rate is from {rate.Date:yyyy-MM-dd}, too old to use."));
        }

        if (last is not null && Math.Abs(rate.SekPerUsd - last.SekPerUsd) / last.SekPerUsd > MaxChange)
        {
            throw new RiksbankRateException(string.Create(CultureInfo.InvariantCulture,
                $"Riksbanken's rate {rate.SekPerUsd} SEK/USD differs more than 20% from the last one ({last.SekPerUsd}) and was not used."));
        }

        return rate;
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Riksbanken SEK/USD rate loaded: {Rate} ({Date})")]
    private static partial void LogLoaded(ILogger logger, decimal rate, DateOnly date);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Riksbanken SEK/USD rate unavailable, keeping the last one: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}

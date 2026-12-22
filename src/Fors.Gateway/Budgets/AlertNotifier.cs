using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Budgets;

/// <summary>
/// Sends alerts to the optional webhook (<c>Gateway:AlertWebhookUrl</c>) from its own bounded queue, so a slow or
/// unreachable receiver never holds up the usage writer or a request. Each alert is posted with a short timeout and no
/// retries (a retried POST could notify twice); alerts that do not fit in the queue are dropped and logged.
/// <list type="bullet">
/// <item>A budget alert is already stored as an <see cref="AlertEvent"/> before it is queued here.</item>
/// <item>A provider account that does not work (credential rejected, out of credit) is told once per provider and cause in
/// <see cref="AccountQuietTime"/> by all instances together, while requests keep failing there. Saving a new credential or
/// closing the circuit starts over (<see cref="ICircuitBreakerStore.ClaimAccountAlertAsync"/>).</item>
/// </list>
/// </summary>
public sealed partial class AlertNotifier : BackgroundService
{
    /// <summary>The named HTTP client; registered without the standard resilience handler.</summary>
    public const string HttpClientName = "alerts";

    public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A provider account that still does not work after this long is worth a reminder.</summary>
    public static readonly TimeSpan AccountQuietTime = TimeSpan.FromHours(24);

    /// <summary>After an alert that was not delivered, a later failure of the account tries again.</summary>
    public static readonly TimeSpan AccountRetryAfter = TimeSpan.FromMinutes(15);

    /// <summary>How often this instance asks the shared store, however many requests fail.</summary>
    private static readonly TimeSpan AccountCheckInterval = TimeSpan.FromMinutes(1);

    private const int Capacity = 1_000;
    private readonly Channel<Notice> _channel = Channel.CreateBounded<Notice>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    private readonly ConcurrentDictionary<(Guid, CircuitReason), DateTimeOffset> _accountChecked = new();
    private readonly IHttpClientFactory _httpClients;
    private readonly ICircuitBreakerStore _store;
    private readonly TimeProvider _time;
    private readonly IOptionsMonitor<GatewayOptions> _options;
    private readonly ILogger<AlertNotifier> _logger;

    public AlertNotifier(IHttpClientFactory httpClients, ICircuitBreakerStore store, TimeProvider time, IOptionsMonitor<GatewayOptions> options, ILogger<AlertNotifier> logger)
    {
        _httpClients = httpClients;
        _store = store;
        _time = time;
        _options = options;
        _logger = logger;
    }

    private abstract record Notice;

    private sealed record BudgetNotice(AlertEvent Alert) : Notice;

    private sealed record AccountNotice(Guid ProviderId, string Provider, CircuitReason Reason, DateTimeOffset At) : Notice;

    /// <summary>Queues the alert for the webhook, if one is configured. Never waits.</summary>
    public void Enqueue(AlertEvent alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        if (_options.CurrentValue.AlertWebhookUrl is not null && !_channel.Writer.TryWrite(new BudgetNotice(alert)))
        {
            LogDropped(_logger, alert.Scope.ToString(), alert.ScopeId, alert.ThresholdPercent);
        }
    }

    /// <summary>
    /// A request failed because the provider's account does not work: queues an alert, if a webhook is configured. Called for
    /// every such failure and never waits; whether the alert is news is decided in the background.
    /// </summary>
    public void EnqueueAccountFailure(ProviderAccount provider, ProviderFailureCause cause)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_options.CurrentValue.AlertWebhookUrl is null)
        {
            return;
        }

        var key = (provider.Id, cause == ProviderFailureCause.OutOfCredit ? CircuitReason.OutOfCredit : CircuitReason.CredentialRejected);
        var now = _time.GetUtcNow();
        var due = _accountChecked.TryGetValue(key, out var last)
            ? now - last >= AccountCheckInterval && _accountChecked.TryUpdate(key, now, last)
            : _accountChecked.TryAdd(key, now);
        if (due && !_channel.Writer.TryWrite(new AccountNotice(provider.Id, provider.Name, key.Item2, now)))
        {
            LogAccountDropped(_logger, provider.Name, key.Item2);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Alerts already queued are still sent (each within SendTimeout) while the host's shutdown time allows.
        _channel.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var notice in _channel.Reader.ReadAllAsync(CancellationToken.None))
        {
            // Not traced: a span would hold the address.
            using var untraced = SuppressInstrumentationScope.Begin();
            switch (notice)
            {
                case BudgetNotice { Alert: var alert }:
                    await PostAsync(new
                    {
                        type = "budget_threshold",
                        scope = alert.Scope.ToString(),
                        scopeId = alert.ScopeId,
                        thresholdPercent = alert.ThresholdPercent,
                        spentUsd = alert.SpentUsd,
                        limitUsd = alert.LimitUsd,
                        // Token quotas: the amounts in tokens (the USD fields are 0).
                        unit = alert.SpentTokens is null ? "Usd" : "Tokens",
                        spentTokens = alert.SpentTokens,
                        limitTokens = alert.LimitTokens,
                        periodStart = alert.PeriodStart,
                    });
                    break;
                case AccountNotice account:
                    await SendAsync(account);
                    break;
            }
        }
    }

    private async Task SendAsync(AccountNotice notice)
    {
        try
        {
            if (!await _store.ClaimAccountAlertAsync(notice.ProviderId, notice.Reason, AccountQuietTime, CancellationToken.None))
            {
                return;
            }

            var sent = await PostAsync(new
            {
                type = "provider_account",
                cause = notice.Reason == CircuitReason.OutOfCredit ? "out_of_credit" : "credential_rejected",
                providerId = notice.ProviderId,
                provider = notice.Provider,
                occurredAt = notice.At,
            });
            if (!sent)
            {
                await _store.RetryAccountAlertAsync(notice.ProviderId, notice.Reason, AccountRetryAfter, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            // The shared store is unavailable: a later failure of the account tries again.
            LogStoreFailed(_logger, ex.GetType().Name, notice.Provider);
        }
    }

    /// <summary>Whether the receiver accepted it. Never throws: that would stop the gateway.</summary>
    private async Task<bool> PostAsync<T>(T payload)
    {
        if (_options.CurrentValue.AlertWebhookUrl is not { } url)
        {
            return false;
        }

        using var timeout = new CancellationTokenSource(SendTimeout);
        try
        {
            using var client = _httpClients.CreateClient(HttpClientName);
            using var response = await client.PostAsJsonAsync(url, payload, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                LogWebhookRefused(_logger, (int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            LogWebhookFailed(_logger, ex.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert webhook failed ({ExceptionType}); the alert was not delivered")]
    private static partial void LogWebhookFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert webhook answered {StatusCode}; the alert was not delivered")]
    private static partial void LogWebhookRefused(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert webhook queue full: alert for {Scope} {ScopeId} at {Threshold} % not sent (it is still stored)")]
    private static partial void LogDropped(ILogger logger, string scope, Guid scopeId, int threshold);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert webhook queue full: alert for provider {Provider} ({Reason}) not sent")]
    private static partial void LogAccountDropped(ILogger logger, string provider, CircuitReason reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shared store unavailable ({ExceptionType}): alert for provider {Provider} not sent")]
    private static partial void LogStoreFailed(ILogger logger, string exceptionType, string provider);
}

using Microsoft.EntityFrameworkCore;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// Tells at the start which enabled providers have an address that is refused (<see cref="ProviderAddressPolicy"/>): one saved
/// before the rule or before a setting changed. Judged as entered; what a name resolves to shows when it is called.
/// </summary>
public sealed partial class ProviderAddressCheck(IServiceScopeFactory scopes, ProviderAddressPolicy addresses, ILogger<ProviderAddressCheck> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            var providers = await db.ProviderAccounts.AsNoTracking().Where(p => p.IsEnabled).Select(p => new { p.Name, p.BaseUrl }).ToListAsync(stoppingToken);
            foreach (var provider in providers)
            {
                if (Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri) && addresses.Problem(uri) is { } problem)
                {
                    LogRefused(logger, provider.Name, problem);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The service stops.
        }
#pragma warning disable CA1031 // A hint in the log must never stop the admin API.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogNotChecked(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Calls to provider {Provider} are refused: {Problem}")]
    private static partial void LogRefused(ILogger logger, string provider, string problem);

    [LoggerMessage(LogLevel.Warning, "The providers' addresses could not be checked at start ({ExceptionType})")]
    private static partial void LogNotChecked(ILogger logger, string exceptionType);
}

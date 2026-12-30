using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Fors.Domain.ContentGuard;
using Fors.Gateway.Authentication;
using Fors.Gateway.Budgets;
using Fors.Gateway.Operations;
using Fors.Gateway.Realtime;
using Fors.Gateway.Requests;
using Fors.Gateway.Routing;
using Fors.Gateway.Usage;

namespace Fors.Gateway;

public static class GatewayServices
{
    /// <summary>
    /// The gateway's options and services, by feature. All are singletons: the request path holds no per-request scope.
    /// Hosted services are registered in the order they start; they stop in reverse.
    /// </summary>
    public static IServiceCollection AddGatewayServices(this IServiceCollection services)
    {
        services.AddValidatedOptions<GatewayOptions>(GatewayOptions.SectionName);

        services.PostConfigure<HealthCheckServiceOptions>(DatabaseReadiness.Use);

        services.AddSingleton<KeyAuthenticator>();
        services.AddSingleton<AuthFailureThrottle>();

        services.AddSingleton<GatewayCatalog>();
        services.AddSingleton<DeploymentLoad>();
        services.AddSingleton<IRouteResolver, RouteResolver>();

        services.AddSingleton(sp =>
        {
            var guard = sp.GetRequiredService<IOptions<GatewayOptions>>().Value.ContentGuard;
            return new ContentGuardRules(guard.PromptInjectionRules, guard.BlockedPatterns);
        });
        services.AddSingleton<BudgetService>();
        services.AddSingleton<GatewayMetrics>();

        // Stopped in the opposite order: the usage writer drains, the budgets it reports are looked at, and their alerts are sent.
        services.AddSingleton<AlertNotifier>();
        services.AddHostedService(sp => sp.GetRequiredService<AlertNotifier>());
        services.AddSingleton<BudgetAlerts>();
        services.AddHostedService(sp => sp.GetRequiredService<BudgetAlerts>());
        services.AddSingleton<UsageWriter>();
        services.AddHostedService(sp => sp.GetRequiredService<UsageWriter>());
        services.AddSingleton<AuthFailureRecorder>();
        services.AddHostedService(sp => sp.GetRequiredService<AuthFailureRecorder>());
        services.AddSingleton<FailedAttemptRecorder>();
        services.AddHostedService(sp => sp.GetRequiredService<FailedAttemptRecorder>());

        // The request pipeline: shared stages and accounting, and one entry point per kind of client request.
        services.AddSingleton<RequestAccounting>();
        services.AddSingleton<RequestRefusals>();
        services.AddSingleton<RequestAuthenticator>();
        services.AddSingleton<RequestAdmission>();
        services.AddSingleton<RequestRouting>();
        services.AddSingleton<ProviderOutcomes>();
        services.AddSingleton<ContentGuardStage>();
        services.AddSingleton<BodyMemory>();
        services.AddSingleton<RequestBodyReader>();
        services.AddSingleton<ProviderAttempts>();
        services.AddSingleton<GatewayRequestHandler>();
        services.AddSingleton<RealtimeSessions>();
        services.AddSingleton<RealtimeRequestHandler>();
        services.AddSingleton<ModelListEndpoint>();
        services.AddSingleton<ContextEndpoint>();
        // One short attempt per alert: the standard resilience handler's retries would POST the same alert several times.
        services.AddHttpClient(AlertNotifier.HttpClientName, c => c.Timeout = AlertNotifier.SendTimeout)
            .RemoveStandardResilienceHandler().RemoveAllLoggers(); // the client's loggers write the address, which can hold a secret
        return services;
    }
}

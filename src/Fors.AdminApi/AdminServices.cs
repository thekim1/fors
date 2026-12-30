using Fors.AdminApi.Attention;
using Fors.AdminApi.Auditing;
using Fors.AdminApi.Budgets;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Discovery;
using Fors.AdminApi.Catalog.Gdm;
using Fors.AdminApi.Catalog.Pricing;
using Fors.AdminApi.Common;
using Fors.AdminApi.DataAccess;
using Fors.AdminApi.Integrations;
using Fors.AdminApi.Keys;
using Fors.AdminApi.Notifications;
using Fors.AdminApi.Operations;
using Fors.AdminApi.Organisation;
using Fors.AdminApi.Reports;
using Fors.AdminApi.RoutingRules;
using Fors.AdminApi.Security;
using Fors.AdminApi.Settings;
using Fors.AdminApi.Setup;
using Fors.Infrastructure;
using Fors.Infrastructure.Providers;
using Fors.Infrastructure.Provisioning;

namespace Fors.AdminApi;

public static class AdminServices
{
    /// <summary>
    /// The admin API's options and services, by feature. Endpoints stay thin and call the scoped services, which carry the
    /// signed-in user through <see cref="AdminContext"/>; endpoints never call each other.
    /// </summary>
    public static IServiceCollection AddAdminServices(this IServiceCollection services)
    {
        services.AddValidatedOptions<AdminOptions>(AdminOptions.SectionName);
        services.AddValidatedOptions<GatewayLinkOptions>(GatewayLinkOptions.SectionName);
        services.AddValidatedOptions<DataApiLinkOptions>(DataApiLinkOptions.SectionName);
        // Only a set authority is checked: the admin API starts without one, and sign-in is then not configured.
        services.AddValidatedOptions<OidcOptions>(OidcOptions.SectionName).Validate<IHostEnvironment>((o, environment) =>
            string.IsNullOrWhiteSpace(o.Authority) || OidcOptions.IsUsableAuthority(o.Authority, !environment.IsDevelopment()), OidcOptions.AuthorityError);
        services.AddValidatedOptions<RetentionOptions>(RetentionOptions.SectionName);
        services.AddValidatedOptions<SetupOptions>(SetupOptions.SectionName);

        services.AddHttpContextAccessor();
        services.AddScoped<AdminContext>();
        services.AddScoped<OwnerScopeResolver>();
        services.AddSingleton<AdminClientAddresses>();
        services.AddSingleton<AccessDeniedThrottle>();

        services.AddScoped<OrganisationService>();
        services.AddScoped<KeyService>();
        services.AddScoped<IntegrationService>();
        services.AddScoped<IntegrationImportService>();
        services.AddSingleton<IntegrationPresets>();
        services.AddTransient<IntegrationProvisioner>();
        services.AddScoped<IntegrationApiService>();
        services.AddSingleton<IntegrationKeyStore>();
        services.AddScoped<DataAccessService>();
        services.AddScoped<BudgetAdminService>();
        services.AddScoped<RoutingRuleValidator>();
        services.AddScoped<RoutingRuleService>();
        services.AddScoped<RoutingRuleTester>();
        services.AddScoped<RoutingRuleImporter>();
        services.AddScoped<ModelReferenceService>();
        services.AddScoped<ImpactService>();
        services.AddScoped<ModelReplaceService>();
        services.AddScoped<ModelAvailabilityService>();
        services.AddScoped<ReportService>();
        services.AddScoped<AuditNames>();
        services.AddScoped<MissingCostService>();
        services.AddScoped<UsageMetricsService>();
        services.AddScoped<PiiIncidentService>();

        services.AddProviderAddressPolicy();
        services.AddScoped<ProviderCatalogService>();
        // One attempt within discovery's own 20 s timeout: an admin testing a connection should not sit through retries.
        services.AddHttpClient(ModelDiscovery.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<ProviderAddressPolicy>()
                .Guard(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) }))
            .RemoveStandardResilienceHandler();
        services.AddSingleton<AzureRetailPrices>();
        services.AddHttpClient(AzureRetailPrices.HttpClientName);
        services.AddSingleton<ModelListService>();
        services.AddHttpClient(ModelListService.HttpClientName);
        services.AddSingleton<GdmCatalogService>();
        services.AddHttpClient(GdmCatalogService.HttpClientName);
        services.AddSingleton<RiksbankExchangeRateService>();
        services.AddHttpClient(RiksbankExchangeRateService.HttpClientName);

        services.AddScoped<OperationsService>();
        services.AddScoped<AttentionService>();
        services.AddScoped<ProviderStabilityService>();
        services.AddScoped<ConfigTransferService>();
        services.AddSingleton<GatewayOperationsClient>();
        services.AddHttpClient(GatewayOperationsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.AddScoped<GatewaySettingsService>();
        services.AddScoped<AlertSettingsService>();
        // The admin console's sign-in values: the deployment's, else the database's (the client secret encrypted), else the defaults.
        services.AddScoped<SignInSettingsService>();
        services.AddSingleton<SignInSecretProtector>();
        // Setup mode: the setup code, sessions and test sign-in; evaluated at start, which writes the code to standard output.
        services.AddSingleton<SetupSecret>();
        services.AddSingleton<SetupCodeThrottle>();
        services.AddSingleton<SetupCallbackThrottle>();
        services.AddSingleton<SetupEventSampler>();
        services.AddSingleton<SetupCleanup>();
        services.AddSingleton(new SetupConsole());
        services.AddSingleton(_ => SetupProviderClient.Create());
        services.AddScoped<SetupMode>();
        services.AddScoped<SetupSessions>();
        services.AddScoped<SetupTestSignIn>();
        services.AddScoped<SetupService>();
        services.AddHostedService<SetupStartup>();
        services.AddHostedService<ProviderAddressCheck>();
        services.AddScoped<BrandingService>();
        services.AddSingleton<BrandingCache>();
        services.AddSingleton<ReleaseCheck>();
        services.AddHttpClient(ReleaseCheck.HttpClientName);

        services.AddSingleton<ChangeAnnouncer>();
        services.AddHostedService(sp => sp.GetRequiredService<ChangeAnnouncer>());

        // Background jobs, singletons so their endpoints can trigger them and read their state.
        services.AddSingleton<RetentionService>();
        services.AddHostedService(sp => sp.GetRequiredService<RetentionService>());
        services.AddSingleton<ModelListSync>();
        services.AddHostedService(sp => sp.GetRequiredService<ModelListSync>());
        services.AddScoped<EmailSettingsService>();
        services.AddScoped<DepartmentEmailService>();
        services.AddSingleton<EmailPasswordProtector>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<EmailNotifier>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailNotifier>());
        services.AddSingleton<ModelAvailabilityCheck>();
        services.AddHostedService(sp => sp.GetRequiredService<ModelAvailabilityCheck>());
        return services;
    }
}

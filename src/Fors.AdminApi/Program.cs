using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scalar.AspNetCore;
using Fors.AdminApi;
using Fors.AdminApi.Catalog;
using Fors.AdminApi.Common;
using Fors.AdminApi.Integrations;
using Fors.AdminApi.Security;
using Fors.AdminApi.Settings;
using Fors.AdminApi.Setup;
using Fors.Domain;
using Fors.Infrastructure;

if (await WebDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddDeploymentSecrets();
builder.AddServiceDefaults();
builder.AddGatewayDatabase();
builder.AddGatewaySecurity();
builder.AddGatewayStores();
builder.AddForsWebDefaults(maxRequestBodySize: 1024 * 1024, errors =>
{
    errors.Title = "The action could not be completed";
    // Concurrent edits and unique or foreign key violations are the caller's to resolve, not internal errors.
    errors.Translators.Add(exception => exception switch
    {
        DbUpdateConcurrencyException => EditVersions.Changed(),
        DbUpdateException { InnerException: PostgresException { SqlState: "23505" or "23503" } } =>
            new ApiFaultException(StatusCodes.Status409Conflict, "The change conflicts with existing data."),
        _ => null,
    });
});
// The admin UI's types are generated from this document (scripts/Update-ApiTypes.ps1).
builder.Services.AddOpenApi(o => o.AddSchemaTransformer((schema, context, _) =>
{
    // A flags enum is described as any text, but the API lists capabilities one by one.
    if (context.JsonTypeInfo.Type == typeof(ProviderCapabilities))
    {
        schema.Type = null;
        schema.Enum = [.. ProviderCatalogService.Capabilities(~ProviderCapabilities.None).Select(c => JsonValue.Create(c.ToString()))];
    }
    return Task.CompletedTask;
}));
builder.Services.AddAdminServices();
builder.Services.AddAdminRateLimiting();
builder.AddAdminAuthentication();
var app = builder.Build();
app.UseForsWebDefaults();
app.UseForsSecurityHeaders(o =>
{
    o.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    o.NoStorePrefixes.Add("/api");
    o.NoStorePrefixes.Add("/bff");
});
app.UseApiReferencePolicy("/scalar", ScalarOptions.NonceHttpContextItemKey);
app.UseProblemDetailsForEmptyErrors("The action could not be completed");
// Outside authentication and authorization, so it sees their 403s and the signed-in user afterwards.
app.UseMiddleware<AdminActivityMiddleware>();
// Before authentication: a setup test's callback (state fors-setup-test.*) is taken here; every other request passes on.
app.UseMiddleware<SetupCallbackMiddleware>();
// Before authentication: the sign-in start, callback and sign-out read the current sign-in values (AdminSignIn).
app.UseMiddleware<AdminSignInRefreshMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
// Before antiforgery: /bff/setup answers 404 to everything while setup mode is closed.
app.UseMiddleware<SetupGateMiddleware>();
app.UseMiddleware<AdminAntiforgeryMiddleware>();
// The sign-in page does not tell which version runs (/bff/user), so /version does not either.
app.MapDefaultEndpoints(versionNeedsSignIn: true);
app.MapAdminAuthentication();
app.MapSetupMode();
app.MapBranding();
app.MapAdminApi();
app.MapIntegrationApi();
app.MapOpenApi().RequireAuthorization(AdminPolicies.Admin);
app.MapScalarApiReference(o => o.WithNonce().DisableDefaultFonts()).RequireAuthorization(AdminPolicies.Admin);
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapFallbackToFile("index.html");
await app.RunAsync();

public partial class Program;

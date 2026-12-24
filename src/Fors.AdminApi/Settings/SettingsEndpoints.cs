using Fors.AdminApi.Catalog.Availability;
using Fors.AdminApi.Catalog.Pricing;
using Fors.AdminApi.Common;
using Fors.AdminApi.Notifications;
using Fors.AdminApi.Security;

namespace Fors.AdminApi.Settings;

public static class SettingsEndpoints
{
    public static void MapSettings(this RouteGroupBuilder api)
    {
        var settings = api.MapGroup("/settings").RequireAuthorization(AdminPolicies.Admin).WithTags("Settings");
        settings.MapGet("/version", (ReleaseCheck releases, CancellationToken ct) => releases.GetAsync(ct))
            .WithName("GetVersion").WithSummary("The running version and the newest release on GitHub (checked at most every 6 hours)");
        settings.MapGet("/network", (GatewaySettingsService service, HttpContext http, CancellationToken ct) => service.GetNetworkAsync(http, ct))
            .WithName("GetNetworkSettings").WithSummary("Trusted reverse proxies, and the connection the admin API saw for this request");
        settings.MapPut("/network", (NetworkSettingsRequest input, GatewaySettingsService service, HttpContext http, CancellationToken ct) =>
            service.SetNetworkAsync(http, input, ct))
            .WithName("SetNetworkSettings").WithSummary("Replaces the trusted reverse proxies; the gateways apply them on their next request");
        settings.MapGet("/personal-data", (GatewaySettingsService service, CancellationToken ct) => service.GetPiiAsync(ct))
            .WithName("GetPersonalDataSettings").WithSummary("The administrators' own personal data filters, and the addresses and numbers that are not flagged");
        settings.MapPut("/personal-data", (PiiSettingsRequest input, GatewaySettingsService service, CancellationToken ct) => service.SetPiiAsync(input, ct))
            .WithName("SetPersonalDataSettings").WithSummary("Replaces the filters and exceptions; the gateways apply them within seconds, to every key with a PII policy");
        settings.MapPost("/personal-data/test", (PiiTestRequest input) => TypedResults.Ok(GatewaySettingsService.TestPii(input)))
            .WithName("TestPersonalDataFilters").WithSummary("What is found in a text with these filters, saved or not; the text is neither stored nor logged");
        settings.MapGet("/sign-in", (SignInSettingsService service, CancellationToken ct) => service.GetAsync(ct))
            .WithName("GetSignInSettings").WithSummary("The admin console's sign-in values and where each comes from; of the client secret only whether it is set");
        settings.MapGet("/request-log", (GatewaySettingsService service, CancellationToken ct) => service.GetRequestLogAsync(ct))
            .WithName("GetRequestLogSettings").WithSummary("Whether the gateways log every request, and until when");
        settings.MapPut("/request-log", (RequestLogSettingsRequest input, GatewaySettingsService service, CancellationToken ct) =>
            service.SetRequestLogAsync(input, ct))
            .WithName("SetRequestLogSettings").WithSummary("Switches logging of every request on (for 24 hours or without a time limit) or off; the gateways apply it within seconds");
        settings.MapGet("/retention", (GatewaySettingsService service, CancellationToken ct) => service.GetRetentionAsync(ct))
            .WithName("GetRetentionSettings").WithSummary("How long usage and audit data are kept, and the nightly removal's state");
        settings.MapPut("/retention", (RetentionSettingsRequest input, GatewaySettingsService service, CancellationToken ct) =>
            service.SetRetentionAsync(input, ct))
            .WithName("SetRetentionSettings").WithSummary("Sets how long usage and audit data are kept; applied at the next run");
        settings.MapPost("/retention/run", async (GatewaySettingsService service, CancellationToken ct) =>
            TypedResults.Accepted("/api/settings/retention", await service.RunRetentionAsync(ct)))
            .WithName("RunRetention").WithSummary("Starts the removal of old data now (it runs in the background)");
        settings.MapGet("/model-prices", (ModelListSync sync) => TypedResults.Ok(sync.Status()))
            .WithName("GetModelPriceSync").WithSummary("Whether model prices follow the models.dev list, and this instance's last update");
        settings.MapPost("/model-prices/run", (ModelListSync sync) =>
            sync.TryTrigger()
                ? TypedResults.Accepted("/api/settings/model-prices", sync.Status())
                : throw new ApiFaultException(409, sync.Enabled ? "A price list check is already running." : "Price list updates are turned off (Admin:AutoUpdatePrices, Admin:PriceListUrl)."))
            .WithName("RunModelPriceSync").WithSummary("Downloads the models.dev list and updates prices and empty model details now (in the background)");
        settings.MapGet("/model-availability", async (ModelAvailabilityCheck check, AdminContext ctx, CancellationToken ct) => TypedResults.Ok(await check.StatusAsync(ctx, ct)))
            .WithName("GetModelAvailabilityCheck").WithSummary("The nightly check of the providers' model lists: this instance's last run, and each provider's last listing");
        settings.MapPost("/model-availability/run", async (ModelAvailabilityCheck check, AdminContext ctx, CancellationToken ct) =>
            check.TryTrigger()
                ? TypedResults.Accepted("/api/settings/model-availability", await check.StatusAsync(ctx, ct))
                : throw new ApiFaultException(409, check.Enabled ? "A model availability check is already running." : "The nightly model availability check is turned off (Admin:CheckModelAvailability)."))
            .WithName("RunModelAvailabilityCheck").WithSummary("Reads every provider's model list now and flags the models it no longer holds (in the background)");
        settings.MapGet("/alerts", (AlertSettingsService service, CancellationToken ct) => service.GetAsync(ct))
            .WithName("GetAlertSettings").WithSummary("Whether the gateway has an alert webhook and in which format it writes to it; never the address");
        settings.MapPost("/alerts/test", (AlertSettingsService service, CancellationToken ct) => service.TestAsync(ct))
            .WithName("SendTestAlert").WithSummary("Lets the gateway send a test alert to its webhook and tells how the receiver answered");
        settings.MapGet("/email", (EmailSettingsService service, CancellationToken ct) => service.GetAsync(ct))
            .WithName("GetEmailSettings").WithSummary("The mail server and who is emailed about what; of the password only whether it is set");
        settings.MapPut("/email", (EmailSettingsRequest input, EmailSettingsService service, CancellationToken ct) => service.SetAsync(input, ct))
            .WithName("SetEmailSettings").WithSummary("Replaces the mail server and the lists of recipients");
        settings.MapPost("/email/test", (EmailTestRequest input, EmailSettingsService service, CancellationToken ct) => service.TestAsync(input, ct))
            .WithName("SendTestEmail").WithSummary("Sends a test email with these values, saved or not, and tells how the mail server answered");
        settings.MapPut("/branding", (BrandingRequest input, BrandingService service, CancellationToken ct) => service.SetNameAsync(input, ct))
            .WithName("SetBrandingName").WithSummary("Sets the organisation name shown in the admin console's menu and on its sign-in page");
        settings.MapPut("/branding/logo", (LogoRequest input, BrandingService service, CancellationToken ct) => service.SetLogoAsync(input, ct))
            .WithName("SetBrandingLogo").WithSummary("Replaces the admin console's logo (PNG, JPEG, WebP or SVG, base64, at most 256 KB)");
        settings.MapDelete("/branding/logo", (BrandingService service, CancellationToken ct) => service.RemoveLogoAsync(ct))
            .WithName("RemoveBrandingLogo").WithSummary("Removes the logo; the admin console shows its built-in icon again");
    }

    /// <summary>
    /// The branding for every visitor, signed in or not (the sign-in page shows it): name and logo URL, and the logo itself.
    /// Answered from <see cref="BrandingCache"/>, so these anonymous requests reach the database at most twice a minute.
    /// </summary>
    public static void MapBranding(this WebApplication app)
    {
        app.MapGet("/bff/branding", async (BrandingCache cache, CancellationToken ct) => TypedResults.Ok((await cache.GetAsync(ct)).Dto))
            .WithTags("Settings").WithName("GetBranding").WithSummary("The organisation name and logo URL the admin console shows");
        app.MapGet(BrandingCache.Snapshot.LogoPath, async (string? v, BrandingCache cache, HttpContext http, CancellationToken ct) =>
        {
            var branding = await cache.GetAsync(ct);
            if (branding.Logo is not { } logo)
            {
                return Results.NotFound();
            }

            // The URL names the logo's hash, so a matching request can be cached for good; any other gets the current logo uncached.
            http.Response.Headers.CacheControl = v == branding.Version ? "public, max-age=31536000, immutable" : "no-cache";
            // Opened directly, an SVG would be a document on this origin: no scripts, no requests, sandboxed.
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; sandbox";
            return Results.Bytes(logo, branding.LogoContentType);
        }).WithTags("Settings").WithName("GetBrandingLogo").WithSummary("The admin console's logo");
    }
}

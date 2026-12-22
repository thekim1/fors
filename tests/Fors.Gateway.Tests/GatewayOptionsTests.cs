using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Fors.Gateway.Budgets;

namespace Fors.Gateway.Tests;

public sealed class GatewayOptionsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)] // the compose files pass an unset FORS_ADMIN_PUBLIC_URL as ""
    [InlineData("https://admin.example.se", true)]
    [InlineData("https://admin.example.se:9443/", true)]
    [InlineData("admin.example.se", false)]
    [InlineData("ftp://admin.example.se", false)]
    public void The_admin_url_is_empty_or_an_http_url(string? adminUrl, bool valid)
    {
        var options = new GatewayOptions { AdminUrl = adminUrl };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        results.Any(r => r.MemberNames.Contains(nameof(GatewayOptions.AdminUrl))).ShouldBe(!valid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)] // the compose files pass an unset FORS_INTEGRATION_API_URL as ""
    [InlineData("https://adminapi:8443/integration/v1", true)]
    [InlineData("adminapi:8443/integration/v1", false)]
    public void The_integration_api_url_is_empty_or_an_http_url(string? url, bool valid)
    {
        var options = new GatewayOptions { IntegrationApiUrl = url };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        results.Any(r => r.MemberNames.Contains(nameof(GatewayOptions.IntegrationApiUrl))).ShouldBe(!valid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)] // the compose files pass an unset FORS_ALERT_WEBHOOK_URL as ""
    [InlineData("https://hooks.example.se/a%20b/token", true)]
    [InlineData("http://alerts.internal:8080", true)]
    [InlineData("hooks.example.se/token", false)]
    [InlineData("ftp://hooks.example.se", false)]
    public void The_alert_webhook_is_empty_or_an_http_url(string? url, bool valid)
    {
        var options = new ConfigurationBuilder()
            .AddInMemoryCollection([new(nameof(GatewayOptions.AlertWebhookUrl), url)]).Build().Get<GatewayOptions>() ?? new GatewayOptions();
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        results.Any(r => r.MemberNames.Contains(nameof(GatewayOptions.AlertWebhookUrl))).ShouldBe(!valid);
        (options.AlertWebhookUrl is null).ShouldBe(string.IsNullOrEmpty(url));
    }

    [Theory]
    [InlineData(null, AlertWebhookFormat.Json, true)]
    [InlineData("teams", AlertWebhookFormat.Teams, true)]
    [InlineData("Slack", AlertWebhookFormat.Slack, true)]
    [InlineData("7", (AlertWebhookFormat)7, false)]
    public void The_alert_format_is_one_of_three(string? format, AlertWebhookFormat expected, bool valid)
    {
        var options = Bind(format);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        results.Any(r => r.MemberNames.Contains(nameof(GatewayOptions.AlertWebhookFormat))).ShouldBe(!valid);
        options.AlertWebhookFormat.ShouldBe(expected);
    }

    [Fact]
    public void An_unknown_alert_format_stops_the_gateway_at_startup() => Should.Throw<InvalidOperationException>(() => Bind("Discord"));

    private static GatewayOptions Bind(string? format) => new ConfigurationBuilder()
        .AddInMemoryCollection([new(nameof(GatewayOptions.AlertWebhookFormat), format)]).Build().Get<GatewayOptions>() ?? new GatewayOptions();

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)] // the compose files pass an unset FORS_OIDC_AUTHORITY as ""
    [InlineData("https://idp.example.se/realms/fors", true)]
    [InlineData("http://idp.example.se/realms/fors", false)]
    [InlineData("idp.example.se", false)]
    public void The_oidc_authority_is_empty_or_an_https_url(string? url, bool valid)
    {
        var options = new GatewayOptions { OidcAuthority = url };
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        results.Any(r => r.MemberNames.Contains(nameof(GatewayOptions.OidcAuthority))).ShouldBe(!valid);
    }
}

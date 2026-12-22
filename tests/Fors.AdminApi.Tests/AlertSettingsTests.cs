using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Operations;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.TestKit;

namespace Fors.AdminApi.Tests;

/// <summary><c>/api/settings/alerts</c>: what the gateway says about its alert webhook, and test alerts.</summary>
public sealed class AlertSettingsTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, 401)]
    [InlineData("viewer", 403)]
    [InlineData("department-admin", 403)]
    public async Task Only_gateway_admins_see_the_webhook_or_send_a_test(string? role, int status)
    {
        using var client = await fixture.ClientAsync(role);
        using var read = await client.GetAsync("/api/settings/alerts", Ct);
        ((int)read.StatusCode).ShouldBe(status);
        using var test = await client.PostAsync("/api/settings/alerts/test", null, Ct);
        ((int)test.StatusCode).ShouldBe(status);
    }

    [Theory]
    [InlineData(null, 200, 502, null)] // the gateway does not answer
    [InlineData(false, 200, 409, null)]
    [InlineData(true, 200, 200, "delivered")]
    [InlineData(true, 404, 200, "failed")]
    public async Task A_test_tells_what_happened_and_is_audited_when_sent(bool? configured, int receiver, int status, string? audited)
    {
        var delivered = configured == true && receiver == 200;
        await using var factory = fixture.Derive(web =>
        {
            web.UseSetting("Gateway:OperationsUrl", "https://gateway.test");
            web.ConfigureTestServices(services => services.AddHttpClient(GatewayOperationsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() =>
                new Gateway(request => configured is not { } on ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = request.Method == HttpMethod.Post
                        ? JsonContent.Create(new AlertTestResult(on, delivered, on ? receiver : null))
                        : JsonContent.Create(new GatewayOperationsStatus("Healthy", "1.0", new UsageWriterStatus(0, 1, 0, null, 0), new AlertWebhookStatus(on, "Teams"))),
                })));
        });
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.RoleHeader, "gateway-admin");
        await client.WithXsrfTokenAsync();
        using var scope = fixture.Services.CreateScope();
        var log = scope.ServiceProvider.GetRequiredService<GatewayDbContext>().AuditLog.AsNoTracking();
        var last = await log.MaxAsync(a => (long?)a.Id, Ct) ?? 0;

        var settings = await client.GetFromJsonAsync<JsonNode>("/api/settings/alerts", Ct);
        settings!["configured"]?.GetValue<bool>().ShouldBe(configured!.Value);
        (settings["configured"] is null).ShouldBe(configured is null);
        using var response = await client.PostAsync("/api/settings/alerts/test", null, Ct);
        ((int)response.StatusCode).ShouldBe(status);
        if (status == 200)
        {
            var result = await response.Content.ReadFromJsonAsync<JsonNode>(Ct);
            (result!["delivered"]!.GetValue<bool>(), result["statusCode"]!.GetValue<int>()).ShouldBe((delivered, receiver));
        }

        var details = await log.Where(a => a.Id > last && a.Action == "run" && a.EntityType == "Settings").Select(a => a.Details).ToListAsync(Ct);
        details.Count(d => d!.Contains("alertTest", StringComparison.OrdinalIgnoreCase)).ShouldBe(audited is null ? 0 : 1);
        details.ShouldAllBe(d => audited == null || d!.Contains(audited, StringComparison.Ordinal));
    }

    private sealed class Gateway(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}

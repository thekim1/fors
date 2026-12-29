using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Fors.AdminApi.Catalog;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Providers;
using Fors.TestKit;

namespace Fors.AdminApi.Tests;

public sealed class ProviderAddressCheckTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_enabled_provider_that_is_refused_is_named_in_the_log_at_start()
    {
        var name = "refused-" + Guid.NewGuid().ToString("N");
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        db.ProviderAccounts.Add(new ProviderAccount { Name = name, BaseUrl = "http://169.254.10.10/v1" });
        db.ProviderAccounts.Add(new ProviderAccount { Name = name + "-off", BaseUrl = "http://169.254.10.10/v1", IsEnabled = false });
        await db.SaveChangesAsync(Ct);
        try
        {
            using var logs = new CapturingLoggerProvider();
            using var loggers = new Microsoft.Extensions.Logging.LoggerFactory([logs]);
            using var check = new ProviderAddressCheck(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture.Services.GetRequiredService<ProviderAddressPolicy>(),
                new Microsoft.Extensions.Logging.Logger<ProviderAddressCheck>(loggers));
            await check.StartAsync(Ct);
            await check.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            logs.Entries.Count(e => e.Message.Contains(name, StringComparison.Ordinal)).ShouldBe(1, logs.Text);
        }
        finally
        {
            await db.ProviderAccounts.Where(p => p.Name.StartsWith(name)).ExecuteDeleteAsync(CancellationToken.None);
        }
    }
}

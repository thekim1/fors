using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Fors.AdminApi.Common;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Security;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Tests;

public sealed class SecurityEventTests(AdminFixture fixture)
{
    [Fact]
    public async Task Audit_entries_become_admin_change_events_once_saved_and_without_details()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        using var loggers = new CapturingLoggerFactory();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "admin-123")], "Test"));
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };
        var ctx = new AdminContext(db, scope.ServiceProvider.GetRequiredService<IInvalidationBus>(), scope.ServiceProvider.GetRequiredService<ChangeAnnouncer>(),
            TimeProvider.System, loggers, http);
        var id = Guid.NewGuid();

        ctx.StageAudit("revoke", "VirtualKey", id, new { secret = "before-value" }, null);
        loggers.Messages.ShouldBeEmpty();

        await ctx.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var message = loggers.Messages.ShouldHaveSingleItem();
        message.ShouldBe($"{SecurityEvents.Category}|admin.change|Admin admin-123: revoke VirtualKey {id}");
        message.ShouldNotContain("before-value");

        await ctx.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        loggers.Messages.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("gpt-4o", "gpt-4o")]
    [InlineData("Ålby kommun – sammanfattning", "Ålby kommun – sammanfattning")]
    [InlineData("/v1/usage\nwarn: forged", "/v1/usage?warn: forged")]
    [InlineData("a\r\n\u001b[2Jb\u0085\u007f", "a???[2Jb??")]
    public void Client_values_are_logged_without_control_characters(string value, string logged)
    {
        var printable = SecurityEvents.Printable(value);
        printable.ShouldBe(logged);
        if (value == logged)
        {
            printable.ShouldBeSameAs(value);
        }
    }

    [Fact]
    public async Task A_saved_change_is_not_reported_as_failed_when_the_gateways_cannot_be_told()
    {
        using var scope = fixture.Services.CreateScope();
        using var loggers = new CapturingLoggerFactory();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "admin-123")], "Test")) } };
        var bus = new FailingBus(failures: 0);
        var time = new FakeTimeProvider();
        using var announcer = new ChangeAnnouncer(bus, time, NullLogger<ChangeAnnouncer>.Instance);
        await announcer.StartAsync(TestContext.Current.CancellationToken);
        var ctx = new AdminContext(scope.ServiceProvider.GetRequiredService<GatewayDbContext>(), bus, announcer, TimeProvider.System, loggers, http);

        await ctx.PublishAsync([InvalidationKind.Keys]);
        bus.Attempts.ShouldBe(1);
        http.HttpContext.Response.Headers.ContainsKey(AdminContext.PropagationHeader).ShouldBeFalse();

        // Down: the request still succeeds, says so in a header and logs a warning, and does not try every kind first.
        bus.Failures = int.MaxValue;
        await ctx.PublishAsync([InvalidationKind.Keys, InvalidationKind.Config]);
        bus.Attempts.ShouldBe(2);
        http.HttpContext.Response.Headers[AdminContext.PropagationHeader].ToString().ShouldBe("delayed");
        loggers.Messages.Count(m => m.StartsWith($"{typeof(AdminContext).FullName}|LogPublishFailed|", StringComparison.Ordinal)).ShouldBe(2);

        // The announcer goes on until the gateways have been told, and then stops.
        for (var i = 0; i < 3; i++)
        {
            await NextTryAsync();
        }

        bus.Published.ShouldBe([InvalidationKind.Keys]);
        bus.Failures = 0;
        await NextTryAsync();
        bus.Published.ShouldBe([InvalidationKind.Keys, InvalidationKind.Keys, InvalidationKind.Config], ignoreOrder: true);
        var attempts = bus.Attempts;
        await NextTryAsync();
        bus.Attempts.ShouldBe(attempts);

        // Redis takes the message and does not answer: the request goes on without it.
        bus.Silent = true;
        var saved = System.Diagnostics.Stopwatch.StartNew();
        await ctx.PublishAsync([InvalidationKind.Keys, InvalidationKind.Config]);
        saved.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(4)); // 1, and some for a busy machine

        async Task NextTryAsync()
        {
            time.Advance(ChangeAnnouncer.RetryInterval);
            await Task.Delay(100, TestContext.Current.CancellationToken); // the attempts run in the background
        }
    }

    private sealed class FailingBus(int failures) : IInvalidationBus
    {
        public int Failures { get; set; } = failures;
        public int Attempts { get; private set; }

        public bool Silent { get; set; }

        public List<InvalidationKind> Published { get; } = [];

        public Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken)
        {
            if (Silent)
            {
                return new TaskCompletionSource().Task;
            }

            if (++Attempts <= Failures)
            {
                return Task.FromException(new InvalidOperationException("Redis unavailable"));
            }

            Published.Add(kind);
            return Task.CompletedTask;
        }

        public IDisposable Subscribe(Action<InvalidationKind> handler) => throw new NotSupportedException();
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Fors.AdminApi.Integrations;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Tests;

/// <summary>How long the Integration API trusts a key it has in memory.</summary>
public sealed class IntegrationKeyStoreTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_no_revocation_can_arrive_a_key_is_asked_for_again_after_five_seconds()
    {
        var hash = await KeyAsync();
        var bus = new SwitchedBus();
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var store = new IntegrationKeyStore(fixture.Services.GetRequiredService<IServiceScopeFactory>(), bus, time);
        (await store.FindAsync(hash, Ct)).ShouldNotBeNull().RevokedAt.ShouldBeNull();
        await RevokeAsync(hash, DateTimeOffset.UtcNow);

        time.Advance(TimeSpan.FromSeconds(20));
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldBeNull(); // connected: a revocation would have been announced

        bus.IsConnected = false;
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldNotBeNull();

        await RevokeAsync(hash, null);
        time.Advance(TimeSpan.FromSeconds(4));
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldNotBeNull(); // read 4 seconds ago
        time.Advance(TimeSpan.FromSeconds(1));
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldBeNull();
    }

    [Fact]
    public async Task An_announced_change_empties_the_memory()
    {
        var hash = await KeyAsync();
        var bus = new SwitchedBus();
        using var store = new IntegrationKeyStore(fixture.Services.GetRequiredService<IServiceScopeFactory>(), bus, TimeProvider.System);
        await store.FindAsync(hash, Ct);
        await RevokeAsync(hash, DateTimeOffset.UtcNow);
        await bus.PublishAsync(InvalidationKind.Config, Ct);
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldBeNull();
        await bus.PublishAsync(InvalidationKind.Keys, Ct);
        (await store.FindAsync(hash, Ct))!.RevokedAt.ShouldNotBeNull();
    }

    private async Task<string> KeyAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var id = Guid.NewGuid().ToString("N");
        var team = new Team { Name = "t" + id, Department = new Department { Name = "d" + id, CostCenterCode = id[..12] } };
        db.VirtualKeys.Add(new VirtualKey { Name = "k" + id, KeyHash = id + id, Prefix = "fors-sk-" + id[..6], Team = team });
        await db.SaveChangesAsync(Ct);
        return id + id;
    }

    private async Task RevokeAsync(string hash, DateTimeOffset? at)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().VirtualKeys.Where(k => k.KeyHash == hash)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, at), Ct);
    }

    private sealed class SwitchedBus : IInvalidationBus
    {
        private readonly InMemoryInvalidationBus _inner = new();

        public bool IsConnected { get; set; } = true;

        public Task PublishAsync(InvalidationKind kind, CancellationToken cancellationToken) => _inner.PublishAsync(kind, cancellationToken);

        public IDisposable Subscribe(Action<InvalidationKind> handler) => _inner.Subscribe(handler);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using Fors.Domain.Entities;
using Fors.TestKit;

namespace Fors.IntegrationTests;

/// <summary>Migration <c>KeyCreatorName</c>: the keys there are get their creator's name from the audit log.</summary>
public sealed class KeyCreatorNameMigrationTests : IAsyncLifetime
{
    private const string Before = "20261222120909_FillMissingCosts";
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Keys_get_the_name_last_recorded_for_their_creator()
    {
        await MigrateAsync(null);
        await using (var db = TestPostgres.Context(_postgres.GetConnectionString()))
        {
            var team = new Team { Name = "Team", Department = new Department { Name = "Department", CostCenterCode = "1" } };
            db.VirtualKeys.AddRange(Key(team, "known", "sub-1"), Key(team, "unknown", "sub-2"), Key(team, "none", null));
            db.AuditLog.AddRange(Entry("sub-1", "Old Name", 1), Entry("sub-1", "New Name", 2), Entry("sub-1", null, 3), Entry("sub-3", "Someone Else", 4));
            await db.SaveChangesAsync(Ct);
        }

        await MigrateAsync(Before);
        await MigrateAsync(null);

        await using var after = TestPostgres.Context(_postgres.GetConnectionString());
        var names = await after.VirtualKeys.ToDictionaryAsync(k => k.Name, k => k.CreatedByName, Ct);
        names.ShouldBe(new Dictionary<string, string?> { ["known"] = "New Name", ["unknown"] = null, ["none"] = null }, ignoreOrder: true);
    }

    private static VirtualKey Key(Team team, string name, string? createdBy) =>
        new() { Team = team, TeamId = team.Id, Name = name, Prefix = name, KeyHash = name, CreatedBy = createdBy };

    private static AuditLogEntry Entry(string actor, string? name, int minute) => new()
    {
        Timestamp = new DateTimeOffset(2026, 12, 1, 0, minute, 0, TimeSpan.Zero), Actor = actor, ActorName = name, Action = "create", EntityType = "Team",
    };

    private async Task MigrateAsync(string? target)
    {
        await using var db = TestPostgres.Context(_postgres.GetConnectionString());
        await db.GetService<IMigrator>().MigrateAsync(target, Ct);
    }
}

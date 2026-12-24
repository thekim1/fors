using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using Fors.TestKit;

namespace Fors.IntegrationTests;

/// <summary>Migration <c>TemplateRuleHeader</c>: the shipped example rule asks for x-fors-route; a rule an admin adopted is left alone.</summary>
public sealed class TemplateRuleHeaderMigrationTests : IAsyncLifetime
{
    private const string Before = "20261219201142_ModelAvailability";
    private const string Template = "0199d2a0-7e00-7000-8000-000000000002";
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Only_the_untouched_example_gets_the_new_header()
    {
        await MigrateAsync(Before);
        (await RuleAsync()).Condition.ShouldBe("""headers["x-ume-route"] == "local" """.TrimEnd());

        await MigrateAsync(null);
        var example = await RuleAsync();
        example.Condition.ShouldBe("""headers["x-fors-route"] == "local" """.TrimEnd());
        example.Description!.ShouldContain("x-fors-route");
        example.Description!.ShouldNotContain("x-ume-route");
        await using (var db = TestPostgres.Context(_postgres.GetConnectionString()))
        {
            db.Database.HasPendingModelChanges().ShouldBeFalse();
        }

        // Back, adopted by an admin, and forward again.
        await MigrateAsync(Before);
        await using (var db = TestPostgres.Context(_postgres.GetConnectionString()))
        {
            var id = Guid.Parse(Template);
            await db.RoutingRules.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsTemplate, false), Ct);
        }
        await MigrateAsync(null);
        (await RuleAsync()).Condition.ShouldContain("x-ume-route");
    }

    private async Task MigrateAsync(string? target)
    {
        await using var db = TestPostgres.Context(_postgres.GetConnectionString());
        await db.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    /// <summary>Only columns that exist on both sides of the migration.</summary>
    private async Task<(string Condition, string? Description)> RuleAsync()
    {
        await using var db = TestPostgres.Context(_postgres.GetConnectionString());
        var id = Guid.Parse(Template);
        var rule = await db.RoutingRules.Where(r => r.Id == id).Select(r => new { r.Condition, r.Description }).SingleAsync(Ct);
        return (rule.Condition, rule.Description);
    }
}

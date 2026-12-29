extern alias Migration;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure;
using Fors.Infrastructure.Persistence;
using Fors.TestKit;
using Migration::Fors.MigrationService;

namespace Fors.IntegrationTests;

/// <summary>
/// The production database roles (deploy/postgres/init.sql and app-roles.sql) against the real schema: the services get only
/// what they need. Here for what the gateway-wide settings and data retention added.
/// </summary>
public sealed class DatabaseRoleTests(DatabaseRolesFixture fixture) : IClassFixture<DatabaseRolesFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Connection(string? user) => fixture.Connection(user);

    [Fact]
    public async Task Admin_role_removes_old_rows_only_through_the_retention_function()
    {
        var admin = Connection("fors_admin");
        (await ScalarAsync<long>(admin, "SELECT fors_retention_step(100)")).ShouldBeGreaterThanOrEqualTo(0);
        (await ScalarAsync<DateTime?>(admin, """SELECT "UsageRetainedFrom" FROM "GatewaySettings" """)).ShouldNotBeNull();

        await ShouldBeDeniedAsync(admin, """DELETE FROM "AuditLog" """);
        await ShouldBeDeniedAsync(admin, """DELETE FROM "UsageRecords" """);
        await ShouldBeDeniedAsync(admin, """DELETE FROM "UsageMonthlyTotals" """);
        await ShouldBeDeniedAsync(admin, """
            INSERT INTO "UsageMonthlyTotals" ("MonthStart", "VirtualKeyId", "TeamId", "DepartmentId", "Endpoint", "RequestedModel", "Requests",
                "SuccessfulRequests", "Fallbacks", "InputTokens", "CachedInputTokens", "OutputTokens", "AudioSeconds", "CostUsd")
            VALUES (now(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 'ChatCompletions', 'm', 1, 1, 0, 0, 0, 0, 0, 0)
            """);
        // Its own settings it may change.
        await ExecuteAsync(admin, """UPDATE "GatewaySettings" SET "UsageRetentionDays" = 400, "TrustedProxies" = '{10.0.0.5}', "PiiFilters" = '[]', "PiiExceptions" = '{}' """);
    }

    [Fact]
    public async Task Only_the_admin_role_reads_and_changes_email_notifications()
    {
        var admin = Connection("fors_admin");
        (await ScalarAsync<long>(admin, """SELECT count(*) FROM "EmailSettings" WHERE NOT "Enabled" """)).ShouldBe(1); // app-roles.sql made the row
        await using (var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(admin).Options))
        {
            // Every column the settings page and the job write, as they write them.
            var settings = await db.EmailSettings.SingleAsync(Ct);
            db.Entry(settings).State = EntityState.Modified;
            db.EmailNotifications.Add(new EmailNotification { RecipientsId = Guid.NewGuid(), Kind = "RouteFails", ItemId = Guid.NewGuid() });
            await db.SaveChangesAsync(Ct);
        }

        await ExecuteAsync(admin, """DELETE FROM "EmailNotifications" """);

        // A department's recipients go with it, though the role may not delete them itself.
        await using (var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(admin).Options))
        {
            var department = new Department { Name = "E-post", CostCenterCode = Guid.NewGuid().ToString("N")[..12] };
            db.Add(department);
            db.DepartmentEmails.Add(new DepartmentEmail { DepartmentId = department.Id, Enabled = true, Addresses = ["a@umea.se"] });
            await db.SaveChangesAsync(Ct);
            await ShouldBeDeniedAsync(admin, """DELETE FROM "DepartmentEmails" """);
            (await db.Departments.Where(d => d.Id == department.Id).ExecuteDeleteAsync(Ct)).ShouldBe(1);
            (await db.DepartmentEmails.AnyAsync(e => e.DepartmentId == department.Id, Ct)).ShouldBeFalse();
        }

        await ShouldBeDeniedAsync(admin, """DELETE FROM "EmailSettings" """);
        foreach (var role in new[] { "fors_gateway", "fors_data" })
        {
            await ShouldBeDeniedAsync(Connection(role), """SELECT count("Host") FROM "EmailSettings" """);
            await ShouldBeDeniedAsync(Connection(role), """SELECT count(*) FROM "EmailNotifications" """);
            await ShouldBeDeniedAsync(Connection(role), """SELECT count("Addresses") FROM "DepartmentEmails" """);
        }
    }

    [Fact]
    public async Task Other_roles_cannot_run_the_retention_function()
    {
        await ShouldBeDeniedAsync(Connection("fors_gateway"), "SELECT fors_retention_step(100)");
        await ShouldBeDeniedAsync(Connection("fors_data"), "SELECT fors_retention_step(100)");
    }

    [Fact]
    public async Task Admin_role_fills_in_missing_costs_only_through_the_function_which_never_changes_a_charged_cost()
    {
        await using var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(Connection("fors_gateway")).Options);
        var request = "req_" + Guid.NewGuid().ToString("N");
        await db.CopyUsageRecordsAsync([.. new[] { 0m, 0m, 0m, 0.5m }.Select((cost, i) => new UsageRecord
        {
            RequestId = request + i, Timestamp = DateTimeOffset.UtcNow, RequestedModel = "m", StatusCode = 200, CostUsd = cost,
        })], Ct);

        var admin = Connection("fors_admin");
        await ShouldBeDeniedAsync(admin, """UPDATE "UsageRecords" SET "CostUsd" = 1""");
        // The second gets no cost, the third an impossible one, and the fourth was charged for.
        (await ScalarAsync<long>(admin, $"""
            SELECT count(*) FROM fors_fill_missing_costs(
                (SELECT array_agg("Id" ORDER BY "RequestId") FROM "UsageRecords" WHERE "RequestId" LIKE '{request}%'), ARRAY[2, -1, 'NaN', 3]::numeric[])
            """)).ShouldBe(1);
        (await ListAsync(admin, $"""SELECT "CostUsd"::float8::text FROM "UsageRecords" WHERE "RequestId" LIKE '{request}%' ORDER BY "RequestId" """))
            .ShouldBe(["2", "0", "0", "0.5"]);

        await ShouldBeDeniedAsync(Connection("fors_gateway"), "SELECT fors_fill_missing_costs(ARRAY[1]::bigint[], ARRAY[1]::numeric[])");
        await ShouldBeDeniedAsync(Connection("fors_data"), "SELECT fors_fill_missing_costs(ARRAY[1]::bigint[], ARRAY[1]::numeric[])");
    }

    [Fact]
    public async Task The_migration_service_applies_its_own_grants_whatever_file_the_deployment_has()
    {
        // A Portainer stack that only re-pulls its images keeps the grants of the version its file came from.
        var file = Path.Combine(Path.GetTempPath(), $"app-roles-{Guid.NewGuid():N}.sql");
        await File.WriteAllTextAsync(file, "GRANT SELECT ON \"ATableThatIsGone\" TO fors_admin;", Ct);
        try
        {
            await ExecuteAsync(Connection("fors_migrator"), "REVOKE EXECUTE ON FUNCTION fors_fill_missing_costs(bigint[], numeric[]) FROM fors_admin");
            using var logs = new CapturingLoggerProvider();
            await fixture.ApplyRolesAsync(file, logs.CreateLogger("migrations"));
            (await ScalarAsync<long>(Connection("fors_admin"), "SELECT count(*) FROM fors_fill_missing_costs(ARRAY[]::bigint[], ARRAY[]::numeric[])")).ShouldBe(0);
            logs.Entries.Single(e => e.Level == LogLevel.Warning).Message.ShouldContain(file);
        }
        finally
        {
            File.Delete(file);
        }

        // This version's own file (Portainer's copy may differ in line endings) and no file at all are fine.
        foreach (var deployed in new[] { DatabaseRolesFixture.RolesSqlPath(), file })
        {
            using var logs = new CapturingLoggerProvider();
            await fixture.ApplyRolesAsync(deployed, logs.CreateLogger("migrations"));
            logs.Entries.ShouldNotContain(e => e.Level >= LogLevel.Warning);
        }
    }

    [Fact]
    public async Task Gateway_reads_settings_and_key_address_lists()
    {
        var gateway = Connection("fors_gateway");
        await ScalarAsync<long>(gateway, """SELECT count(*) FROM "GatewaySettings" """);
        await ScalarAsync<long>(gateway, """SELECT count("AllowedIpRanges") FROM "VirtualKeys" """);
        await ShouldBeDeniedAsync(gateway, """UPDATE "GatewaySettings" SET "TrustedProxies" = '{}' """);
    }

    [Fact]
    public async Task Gateway_writes_usage_with_copy_and_sets_last_used()
    {
        await using var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(Connection("fors_gateway")).Options);
        var requestId = "req_" + Guid.NewGuid().ToString("N");
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            await db.CopyUsageRecordsAsync(
                [new UsageRecord { RequestId = requestId, Timestamp = DateTimeOffset.UtcNow, RequestedModel = "m", StatusCode = 200 }], Ct);
            await db.UpdateKeysLastUsedAsync([(Guid.NewGuid(), DateTimeOffset.UtcNow)], Ct);
            await transaction.CommitAsync(Ct);
        }

        (await ScalarAsync<long>(Connection("fors_gateway"), $"""SELECT count(*) FROM "UsageRecords" WHERE "RequestId" = '{requestId}' """)).ShouldBe(1);
    }

    [Fact]
    public async Task Gateway_role_stores_a_budget_alert_once()
    {
        await using var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(Connection("fors_gateway")).Options);
        var budget = Guid.NewGuid();
        AlertEvent Alert(int threshold) => new()
        {
            BudgetId = budget, Scope = BudgetScope.Team, ScopeId = Guid.NewGuid(), PeriodStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(1)),
            ThresholdPercent = threshold, SpentTokens = 800, LimitTokens = 1000, Timestamp = DateTimeOffset.UtcNow,
        };

        var first = Alert(80);
        (await db.AddAlertAsync(first, Ct)).ShouldBeTrue();
        (await db.AddAlertAsync(first, Ct)).ShouldBeTrue(); // run again because the answer was lost: still this instance's to send
        (await db.AddAlertAsync(Alert(80), Ct)).ShouldBeFalse(); // another instance was first
        (await db.AddAlertAsync(Alert(100), Ct)).ShouldBeTrue();

        var stored = await db.AlertEvents.AsNoTracking().Where(a => a.BudgetId == budget).OrderBy(a => a.ThresholdPercent).ToListAsync(Ct);
        stored.Select(a => (a.ThresholdPercent, a.Scope, a.SpentTokens, a.Acknowledged)).ShouldBe([(80, BudgetScope.Team, 800, false), (100, BudgetScope.Team, 800, false)]);
    }

    [Fact]
    public async Task Gateway_role_can_write_failed_attempts_and_only_retention_removes_them()
    {
        await using var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(Connection("fors_gateway")).Options);
        db.FailedAttempts.Add(new FailedAttempt
        {
            FirstSeen = DateTimeOffset.UtcNow, LastSeen = DateTimeOffset.UtcNow, ProviderAccountId = Guid.NewGuid(), ProviderName = "p", StatusCode = 401, Count = 1,
        });
        await db.SaveChangesAsync(Ct);
        await ShouldBeDeniedAsync(Connection("fors_gateway"), """DELETE FROM "FailedAttempts" """);
        await ShouldBeDeniedAsync(Connection("fors_admin"), """DELETE FROM "FailedAttempts" """);
        await ShouldBeDeniedAsync(Connection("fors_data"), """SELECT count(*) FROM "FailedAttempts" """);
    }

    [Fact]
    public async Task Data_api_reads_monthly_totals_and_the_retention_boundary_only()
    {
        var data = Connection("fors_data");
        await ScalarAsync<long>(data, """SELECT count(*) FROM "UsageMonthlyTotals" """);
        await ScalarAsync<long>(data, """SELECT count("UsageRetainedFrom") FROM "GatewaySettings" """);
        await ScalarAsync<long>(data, """SELECT count("AllowedIpRanges") FROM "VirtualKeys" """);
        await ShouldBeDeniedAsync(data, """SELECT "TrustedProxies" FROM "GatewaySettings" """);
    }

    [Fact]
    public async Task Each_role_reads_and_writes_exactly_the_tables_it_needs()
    {
        // A new table must be added to app-roles.sql on purpose: until then no service can read it and this test fails.
        string[] all = [.. await ListAsync(Connection(null), """
            SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY 1
            """)];
        string[] notForGateway = ["VirtualKeys" /* column by column */, "AuditLog", "DataApiKeys", "Branding", "SignInSettings", "SetupSessions", "SetupTests", "EmailSettings", "DepartmentEmails", "EmailNotifications", "__EFMigrationsHistory"];
        string[] own = ["SetupSessions", "SetupTests", "EmailNotifications"]; // short-lived state of the admin API

        (await PrivilegesAsync("fors_gateway", "SELECT")).ShouldBe([.. all.Except(notForGateway)], ignoreOrder: true);
        (await PrivilegesAsync("fors_gateway", "INSERT")).ShouldBe(["AlertEvents", "AuthFailures", "FailedAttempts", "UsageRecords"], ignoreOrder: true);
        (await PrivilegesAsync("fors_gateway", "UPDATE")).ShouldBeEmpty();
        (await PrivilegesAsync("fors_gateway", "DELETE")).ShouldBeEmpty();

        (await PrivilegesAsync("fors_admin", "SELECT")).ShouldBe(all, ignoreOrder: true);
        (await PrivilegesAsync("fors_admin", "INSERT")).ShouldBe([.. Configuration, .. own, "DepartmentEmails", "AuditLog", "DataProtectionKeys"], ignoreOrder: true);
        (await PrivilegesAsync("fors_admin", "UPDATE")).ShouldBe([.. Configuration, .. own, "DepartmentEmails"], ignoreOrder: true);
        (await PrivilegesAsync("fors_admin", "DELETE")).ShouldBe([.. Configuration, .. own], ignoreOrder: true);
    }

    [Fact]
    public async Task Gateway_cannot_read_the_audit_log_or_data_api_keys_or_add_data_protection_keys()
    {
        var gateway = Connection("fors_gateway");
        await ShouldBeDeniedAsync(gateway, """SELECT count(*) FROM "AuditLog" """);
        await ShouldBeDeniedAsync(gateway, """SELECT count(*) FROM "DataApiKeys" """);
        await ShouldBeDeniedAsync(gateway, """INSERT INTO "DataProtectionKeys" ("FriendlyName", "Xml") VALUES ('k', '<key/>')""");
        await ShouldBeDeniedAsync(gateway, """UPDATE "VirtualKeys" SET "IsEnabled" = true""");
    }

    [Fact]
    public async Task The_gateway_reads_every_column_of_a_client_key_but_its_encrypted_secret()
    {
        var gateway = Connection("fors_gateway");
        string[] all = [.. await ListAsync(Connection(null), "SELECT column_name FROM information_schema.columns WHERE table_name = 'VirtualKeys' ORDER BY 1")];
        // A new column must be added to app-roles.sql on purpose: until then the gateway cannot load any key and this test fails.
        (await ListAsync(gateway, """
            SELECT column_name FROM information_schema.columns WHERE table_name = 'VirtualKeys' AND has_column_privilege('"VirtualKeys"', column_name, 'SELECT') ORDER BY 1
            """)).ShouldBe([.. all.Except(["EncryptedSecret"])], ignoreOrder: true);
        await ShouldBeDeniedAsync(gateway, """SELECT "EncryptedSecret" FROM "VirtualKeys" """);
        await ShouldBeDeniedAsync(gateway, """SELECT * FROM "VirtualKeys" """);

        // The gateway's own model loads whole keys within these rights.
        var options = new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(gateway);
        WithoutClientKeySecrets.Use(options);
        await using var db = new GatewayDbContext(options.Options);
        await db.VirtualKeys.AsNoTracking().Include(k => k.Team).ThenInclude(t => t!.Department).Include(k => k.Integration).ToListAsync(Ct);
        await db.KeyRotationMapAsync(Ct);
    }

    [Fact]
    public async Task Admin_role_cannot_move_the_retention_boundary()
    {
        var admin = Connection("fors_admin");
        await ShouldBeDeniedAsync(admin, """UPDATE "GatewaySettings" SET "UsageRetainedFrom" = now() - interval '10 years'""");
        await ShouldBeDeniedAsync(admin, """DELETE FROM "GatewaySettings" """);
        await ShouldBeDeniedAsync(admin, """INSERT INTO "GatewaySettings" ("Id", "TrustedProxies") VALUES (2, '{}')""");
        await ExecuteAsync(admin, """
            UPDATE "GatewaySettings" SET "LogAllRequests" = false, "LogAllRequestsUntil" = NULL, "UpdatedAt" = now(),
                "AuditRetentionDays" = 365, "RetentionLastRunAt" = now(), "RetentionLastRunDeleted" = 0, "RetentionLastRunError" = NULL
            """);
    }

    [Fact]
    public async Task Only_the_admin_role_reads_and_updates_the_branding_and_the_gateway_reads_only_the_name()
    {
        var admin = Connection("fors_admin");
        (await ScalarAsync<string>(admin, """SELECT "OrganisationName" FROM "Branding" """)).ShouldBe(""); // a new installation names no organisation
        await ExecuteAsync(admin, """UPDATE "Branding" SET "OrganisationName" = "OrganisationName", "UpdatedAt" = now() """);
        await ShouldBeDeniedAsync(admin, """INSERT INTO "Branding" ("Id") VALUES (2)""");
        await ShouldBeDeniedAsync(admin, """DELETE FROM "Branding" """);
        // The gateway reads only the name (for integrations' context), never the logo; the Data API has no use for either.
        (await ScalarAsync<string>(Connection("fors_gateway"), """SELECT "OrganisationName" FROM "Branding" """)).ShouldNotBeNull();
        await ShouldBeDeniedAsync(Connection("fors_gateway"), """SELECT "Logo" FROM "Branding" """);
        await ShouldBeDeniedAsync(Connection("fors_gateway"), """SELECT * FROM "Branding" """);
        await ShouldBeDeniedAsync(Connection("fors_gateway"), """UPDATE "Branding" SET "OrganisationName" = "OrganisationName" """);
        await ShouldBeDeniedAsync(Connection("fors_data"), """SELECT count(*) FROM "Branding" """);
    }

    [Fact]
    public async Task The_gateway_reads_only_the_stored_sign_in_authority_never_the_client_secret()
    {
        var admin = Connection("fors_admin");
        (await ScalarAsync<long>(admin, """SELECT count(*) FROM "SignInSettings" """)).ShouldBe(1); // created by app-roles.sql
        await ExecuteAsync(admin, """
            UPDATE "SignInSettings" SET "Authority" = "Authority", "ClientId" = "ClientId", "RoleClaim" = "RoleClaim", "DepartmentClaim" = "DepartmentClaim",
                "TeamClaim" = "TeamClaim", "GroupClaim" = "GroupClaim", "ExtraScopes" = "ExtraScopes", "EncryptedClientSecret" = "EncryptedClientSecret",
                "ClientSecretSetAt" = "ClientSecretSetAt", "ClientSecretExpiresOn" = "ClientSecretExpiresOn", "UpdatedAt" = now(),
                "SetupCompletedAt" = "SetupCompletedAt", "SetupNonce" = "SetupNonce", "SetupOpenedAt" = "SetupOpenedAt", "SetupReopenConsumed" = "SetupReopenConsumed"
            """);
        // Setup mode's lock (SetupLock) needs no grant: an advisory lock.
        await ScalarAsync<long>(admin, "SELECT count(*) FROM (SELECT pg_advisory_xact_lock(1)) AS l");
        (await ScalarAsync<string?>(admin, """SELECT "EncryptedClientSecret" FROM "SignInSettings" """)).ShouldBeNull();
        await ShouldBeDeniedAsync(admin, """INSERT INTO "SignInSettings" ("Id", "ExtraScopes") VALUES (2, '{}')""");
        await ShouldBeDeniedAsync(admin, """DELETE FROM "SignInSettings" """);

        // The gateway hands the authority to integrations; the encrypted secret it can neither read nor change. The Data API has no use for any of it.
        var gateway = Connection("fors_gateway");
        await ScalarAsync<string?>(gateway, """SELECT "Authority" FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(gateway, """SELECT "EncryptedClientSecret" FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(gateway, """SELECT "ClientId" FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(gateway, """SELECT "SetupNonce" FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(gateway, """SELECT count(*) FROM "SetupSessions" """);
        await ShouldBeDeniedAsync(gateway, """SELECT count(*) FROM "SetupTests" """);
        await ShouldBeDeniedAsync(gateway, """SELECT * FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(gateway, """UPDATE "SignInSettings" SET "Authority" = NULL""");
        await ShouldBeDeniedAsync(Connection("fors_data"), """SELECT count(*) FROM "SignInSettings" """);
        await ShouldBeDeniedAsync(Connection("fors_data"), """SELECT count(*) FROM "SetupSessions" """);
    }

    [Fact]
    public async Task Applying_the_roles_again_keeps_the_same_grants()
    {
        var before = await PrivilegesAsync("fors_gateway", "SELECT");
        await fixture.ApplyRolesAsync();
        (await PrivilegesAsync("fors_gateway", "SELECT")).ShouldBe(before, ignoreOrder: true);
        (await ScalarAsync<long>(Connection("fors_gateway"), """SELECT count(*) FROM "GatewaySettings" """)).ShouldBe(1);
    }

    [Fact]
    public async Task Gateway_decrypts_with_keys_the_admin_role_created()
    {
        await using var admin = DataProtection(Connection("fors_admin"), createKeys: true);
        var ciphertext = admin.GetRequiredService<IDataProtectionProvider>().CreateProtector("role-test").Protect("provider-secret");

        await using var gateway = DataProtection(Connection("fors_gateway"), createKeys: false);
        gateway.GetRequiredService<IDataProtectionProvider>().CreateProtector("role-test").Unprotect(ciphertext).ShouldBe("provider-secret");
    }

    private static readonly string[] Configuration = ["Departments", "Teams", "VirtualKeys", "Integrations", "DataApiKeys", "ProviderAccounts",
        "ModelDeployments", "ModelPrices", "RouteAliases", "RouteTargets", "RoutingRules", "RoutingRuleTargets", "Budgets"];

    private static ServiceProvider DataProtection(string connectionString, bool createKeys)
    {
        var services = new ServiceCollection();
        services.AddDbContext<GatewayDbContext>(o => o.UseNpgsql(connectionString));
        var dp = services.AddDataProtection().SetApplicationName(InfrastructureExtensions.DataProtectionApplicationName)
            .PersistKeysToDbContext<GatewayDbContext>();
        if (!createKeys)
        {
            dp.DisableAutomaticKeyGeneration();
        }

        return services.BuildServiceProvider();
    }

    /// <summary>Tables on which <paramref name="role"/> holds <paramref name="privilege"/> for the whole table.</summary>
    private async Task<List<string>> PrivilegesAsync(string role, string privilege) => await ListAsync(Connection(null), $"""
        SELECT table_name FROM information_schema.table_privileges
        WHERE table_schema = 'public' AND grantee = '{role}' AND privilege_type = '{privilege}'
        """);

    private static async Task<List<string>> ListAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull or null ? default! : (T)value;
    }

    private static async Task ShouldBeDeniedAsync(string connectionString, string sql)
    {
        var error = await Should.ThrowAsync<PostgresException>(() => ExecuteAsync(connectionString, sql));
        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }
}

/// <summary>One database with the production roles (init.sql without its secret files, then app-roles.sql) for all tests.</summary>
public sealed class DatabaseRolesFixture : IAsyncLifetime
{
    private const string Password = "role-test-password";
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await DatabaseRoleTests.ExecuteAsync(_postgres.GetConnectionString(), $"""
            CREATE ROLE fors_migrator LOGIN NOSUPERUSER PASSWORD '{Password}';
            CREATE ROLE fors_gateway LOGIN NOSUPERUSER PASSWORD '{Password}';
            CREATE ROLE fors_admin LOGIN NOSUPERUSER PASSWORD '{Password}';
            CREATE ROLE fors_data LOGIN NOSUPERUSER PASSWORD '{Password}';
            """);
        await DatabaseRoleTests.ExecuteAsync(_postgres.GetConnectionString(), "CREATE DATABASE gatewaydb OWNER fors_migrator");
        await DatabaseRoleTests.ExecuteAsync(Connection(null), """
            REVOKE ALL ON DATABASE gatewaydb FROM PUBLIC;
            GRANT CONNECT ON DATABASE gatewaydb TO fors_gateway, fors_admin;
            REVOKE ALL ON SCHEMA public FROM PUBLIC;
            ALTER SCHEMA public OWNER TO fors_migrator;
            GRANT USAGE ON SCHEMA public TO fors_gateway, fors_admin;
            """);
        await TestPostgres.MigrateAsync(Connection("fors_migrator"));
        await ApplyRolesAsync();
    }

    /// <summary>Applies the grants with the migration service's code, as the schema owner.</summary>
    public async Task ApplyRolesAsync(string? deployedFile = null, ILogger? logger = null)
    {
        await using var db = new GatewayDbContext(new DbContextOptionsBuilder<GatewayDbContext>().UseNpgsql(Connection("fors_migrator")).Options);
        await DatabaseRoles.ApplyAsync(db, deployedFile ?? RolesSqlPath(), logger ?? NullLogger.Instance, CancellationToken.None);
    }

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    public string Connection(string? user)
    {
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = "gatewaydb" };
        if (user is not null)
        {
            builder.Username = user;
            builder.Password = Password;
        }

        return builder.ConnectionString;
    }

    public static string RolesSqlPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "deploy", "postgres", "app-roles.sql");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("deploy/postgres/app-roles.sql not found above the test output directory.");
    }
}

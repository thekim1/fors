using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Domain.Pii;
using Fors.Domain.Requests;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Persistence;

public sealed class GatewayDbContext(DbContextOptions<GatewayDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<VirtualKey> VirtualKeys => Set<VirtualKey>();
    public DbSet<Integration> Integrations => Set<Integration>();
    public DbSet<DataApiKey> DataApiKeys => Set<DataApiKey>();
    public DbSet<ProviderAccount> ProviderAccounts => Set<ProviderAccount>();
    public DbSet<ModelDeployment> ModelDeployments => Set<ModelDeployment>();
    public DbSet<ModelPrice> ModelPrices => Set<ModelPrice>();
    public DbSet<RouteAlias> RouteAliases => Set<RouteAlias>();
    public DbSet<RouteTarget> RouteTargets => Set<RouteTarget>();
    public DbSet<RoutingRule> RoutingRules => Set<RoutingRule>();
    public DbSet<RoutingRuleTarget> RoutingRuleTargets => Set<RoutingRuleTarget>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<GatewaySettings> Settings => Set<GatewaySettings>();
    public DbSet<Branding> Branding => Set<Branding>();
    public DbSet<SignInSettings> SignInSettings => Set<SignInSettings>();
    public DbSet<EmailSettings> EmailSettings => Set<EmailSettings>();
    public DbSet<DepartmentEmail> DepartmentEmails => Set<DepartmentEmail>();
    public DbSet<EmailNotification> EmailNotifications => Set<EmailNotification>();
    public DbSet<SetupSession> SetupSessions => Set<SetupSession>();
    public DbSet<SetupTest> SetupTests => Set<SetupTest>();
    public DbSet<UsageRecord> UsageRecords => Set<UsageRecord>();
    public DbSet<UsageMonthlyTotal> UsageMonthlyTotals => Set<UsageMonthlyTotal>();
    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();
    public DbSet<AlertEvent> AlertEvents => Set<AlertEvent>();
    public DbSet<AuthFailure> AuthFailures => Set<AuthFailure>();
    public DbSet<FailedAttempt> FailedAttempts => Set<FailedAttempt>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Department>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.CostCenterCode).HasMaxLength(50);
            e.HasIndex(x => x.CostCenterCode).IsUnique();
            e.HasMany(x => x.Teams).WithOne(x => x.Department).HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Team>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => new { x.DepartmentId, x.Name }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(100);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasMany(x => x.VirtualKeys).WithOne(x => x.Team).HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Restrict);
            PolicyColumn(e.Property(x => x.RequestPolicy));
        });

        modelBuilder.Entity<VirtualKey>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Prefix).HasMaxLength(20);
            e.Property(x => x.KeyHash).HasMaxLength(64);
            e.Property(x => x.EncryptedSecret).HasMaxLength(1000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.CreatedByName).HasMaxLength(200);
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.Property(x => x.RotatedToKeyId).IsConcurrencyToken();
            e.Property(x => x.RevokedAt).IsConcurrencyToken();
            e.Property(x => x.PiiPolicy).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.AttachmentPolicy).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ContentGuardPolicy).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.ContentGuardPolicy.Off);
            PolicyColumn(e.Property(x => x.RequestPolicy));
            e.Property(x => x.IntegrationRole).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.IntegrationRole.None);
            e.HasOne(x => x.Integration).WithMany().HasForeignKey(x => x.IntegrationId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.IntegrationId);
            e.Ignore(x => x.AssignedKeys);
            e.Ignore(x => x.OwnAllowedResidencies);
            e.Ignore(x => x.NoCommonResidency);
            e.Ignore(x => x.Organisation);
        });

        modelBuilder.Entity<Integration>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasOne(x => x.OwnerTeam).WithMany().HasForeignKey(x => x.OwnerTeamId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DataApiKey>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Prefix).HasMaxLength(20);
            e.Property(x => x.KeyHash).HasMaxLength(64);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<ProviderAccount>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.BaseUrl).HasMaxLength(500);
            e.Property(x => x.EncryptedCredential).HasMaxLength(4000);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.AuthMode).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Residency).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ModelsCheckError).HasMaxLength(500);
            e.Ignore(x => x.SupportedCapabilities);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Deployments).WithOne(x => x.ProviderAccount).HasForeignKey(x => x.ProviderAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ModelDeployment>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.UpstreamModel).HasMaxLength(200);
            e.Property(x => x.BaseModel).HasMaxLength(200);
            e.Ignore(x => x.ModelName);
            e.Ignore(x => x.IsUnlisted);
            e.Ignore(x => x.RetiresOn);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ParameterProfile).HasConversion<string>().HasMaxLength(30);
            // Null = the provider's residency, address and authentication.
            e.Property(x => x.Residency).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Publisher).HasMaxLength(100);
            e.Property(x => x.RequestBaseUrl).HasMaxLength(500);
            e.Property(x => x.RequestAuthMode).HasConversion<string>().HasMaxLength(30);
            // Unique per provider: two providers may offer a model of the same name (see PublicModelNames).
            e.HasIndex(x => new { x.ProviderAccountId, x.Name }).IsUnique();
            e.HasMany(x => x.Prices).WithOne().HasForeignKey(x => x.ModelDeploymentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModelPrice>(e =>
        {
            e.Property(x => x.InputPerMillionUsd).HasPrecision(18, 6);
            e.Property(x => x.CachedInputPerMillionUsd).HasPrecision(18, 6);
            e.Property(x => x.CacheWriteInputPerMillionUsd).HasPrecision(18, 6);
            e.Property(x => x.OutputPerMillionUsd).HasPrecision(18, 6);
            // Ten decimals: a price entered per second or per hour is stored per minute without rounding it.
            e.Property(x => x.AudioPerMinuteUsd).HasPrecision(18, 10);
            e.Property(x => x.AudioInputPerMillionUsd).HasPrecision(18, 6);
            e.Property(x => x.AudioOutputPerMillionUsd).HasPrecision(18, 6);
            e.Property(x => x.PerImageUsd).HasPrecision(18, 6);
            e.Property(x => x.PerPageUsd).HasPrecision(18, 6);
            e.Property(x => x.PerMegapixelUsd).HasPrecision(18, 6);
            e.Property(x => x.Source).HasMaxLength(300);
            e.HasIndex(x => new { x.ModelDeploymentId, x.EffectiveFrom }).IsUnique();
        });

        modelBuilder.Entity<RouteAlias>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Targets).WithOne().HasForeignKey(x => x.RouteAliasId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RouteTarget>(e =>
            e.HasOne(x => x.ModelDeployment).WithMany().HasForeignKey(x => x.ModelDeploymentId).OnDelete(DeleteBehavior.Restrict));

        modelBuilder.Entity<RoutingRule>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Condition).HasMaxLength(2000);
            e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Scope, x.Priority });
            e.HasMany(x => x.Targets).WithOne().HasForeignKey(x => x.RoutingRuleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoutingRuleTarget>(e => e.Property(x => x.Model).HasMaxLength(200));

        modelBuilder.Entity<Budget>(e =>
        {
            e.Property(x => x.LimitUsd).HasPrecision(18, 2);
            e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Period).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Unit).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.BudgetUnit.Usd); // existing budgets count USD
            e.Property(x => x.Residency).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Scope, x.ScopeId });
        });

        modelBuilder.Entity<GatewaySettings>(e =>
        {
            e.ToTable("GatewaySettings", t =>
            {
                t.HasCheckConstraint("CK_GatewaySettings_Singleton", $"\"Id\" = {GatewaySettings.SingletonId}");
                t.HasCheckConstraint("CK_GatewaySettings_UsageRetention", $"\"UsageRetentionDays\" BETWEEN {RetentionPolicy.MinimumDays} AND {RetentionPolicy.MaximumDays}");
                t.HasCheckConstraint("CK_GatewaySettings_AuditRetention",
                    $"\"AuditRetentionDays\" IS NULL OR \"AuditRetentionDays\" BETWEEN {RetentionPolicy.MinimumDays} AND {RetentionPolicy.MaximumDays}");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.UsageRetentionDays).HasDefaultValue(RetentionPolicy.DefaultDays);
            VersionColumn(e.Property(x => x.NetworkVersion));
            VersionColumn(e.Property(x => x.PiiVersion));
            VersionColumn(e.Property(x => x.RetentionVersion));
            e.Property(x => x.RetentionLastRunError).HasMaxLength(500);
            // Replaced as a whole, never changed in place. The defaults let app-roles.sql make the row without naming them.
            e.Property(x => x.PiiFilters).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
                new ValueConverter<List<PiiFilter>, string>(
                    f => System.Text.Json.JsonSerializer.Serialize(f, PolicyJson),
                    s => System.Text.Json.JsonSerializer.Deserialize<List<PiiFilter>>(s, PolicyJson) ?? new List<PiiFilter>()),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<PiiFilter>>(
                    (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                    f => f.Count,
                    f => f.ToList()));
            e.Property(x => x.PiiExceptions).HasDefaultValueSql("ARRAY[]::text[]");
        });

        modelBuilder.Entity<Branding>(e =>
        {
            e.ToTable("Branding", t =>
            {
                t.HasCheckConstraint("CK_Branding_Singleton", $"\"Id\" = {Domain.Entities.Branding.SingletonId}");
                t.HasCheckConstraint("CK_Branding_LogoSize", $"\"Logo\" IS NULL OR octet_length(\"Logo\") <= {Domain.Entities.Branding.MaxLogoBytes}");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OrganisationName).HasMaxLength(Domain.Entities.Branding.MaxOrganisationNameLength).HasDefaultValue(Domain.Entities.Branding.DefaultOrganisationName);
            e.Property(x => x.LogoContentType).HasMaxLength(50);
        });

        modelBuilder.Entity<SignInSettings>(e =>
        {
            e.ToTable("SignInSettings", t => t.HasCheckConstraint("CK_SignInSettings_Singleton", $"\"Id\" = {Domain.Entities.SignInSettings.SingletonId}"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Authority).HasMaxLength(Domain.Entities.SignInSettings.MaxAuthorityLength);
            e.Property(x => x.ClientId).HasMaxLength(Domain.Entities.SignInSettings.MaxValueLength);
            e.Property(x => x.RoleClaim).HasMaxLength(Domain.Entities.SignInSettings.MaxValueLength);
            e.Property(x => x.DepartmentClaim).HasMaxLength(Domain.Entities.SignInSettings.MaxValueLength);
            e.Property(x => x.TeamClaim).HasMaxLength(Domain.Entities.SignInSettings.MaxValueLength);
            e.Property(x => x.GroupClaim).HasMaxLength(Domain.Entities.SignInSettings.MaxValueLength);
            e.Property(x => x.EncryptedClientSecret).HasMaxLength(Domain.Entities.SignInSettings.MaxEncryptedClientSecretLength);
            e.Property(x => x.SetupNonce).HasMaxLength(Domain.Entities.SignInSettings.MaxSetupNonceLength);
            e.Property(x => x.SetupReopenConsumed).HasMaxLength(Domain.Entities.SignInSettings.MaxSetupReopenLength);
        });

        modelBuilder.Entity<EmailSettings>(e =>
        {
            e.ToTable("EmailSettings", t => t.HasCheckConstraint("CK_EmailSettings_Singleton", $"\"Id\" = {Domain.Entities.EmailSettings.SingletonId}"));
            e.Property(x => x.Id).ValueGeneratedNever();
            // The defaults let app-roles.sql make the row without naming the columns.
            e.Property(x => x.Host).HasMaxLength(Domain.Entities.EmailSettings.MaxHostLength).HasDefaultValue("");
            e.Property(x => x.Port).HasDefaultValue(587).HasSentinel(587);
            e.Property(x => x.Security).HasConversion<string>().HasMaxLength(20).HasDefaultValue(EmailSecurity.StartTls);
            e.Property(x => x.UserName).HasMaxLength(Domain.Entities.EmailSettings.MaxUserNameLength);
            e.Property(x => x.EncryptedPassword).HasMaxLength(Domain.Entities.EmailSettings.MaxEncryptedPasswordLength);
            e.Property(x => x.FromAddress).HasMaxLength(EmailAddresses.MaxLength).HasDefaultValue("");
            e.Property(x => x.ConsoleUrl).HasMaxLength(Domain.Entities.EmailSettings.MaxConsoleUrlLength);
            e.Property(x => x.Enabled).HasDefaultValue(false);
            e.Property(x => x.LastFailure).HasConversion<string>().HasMaxLength(40);
            // Replaced as a whole, never changed in place.
            e.Property(x => x.Recipients).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
                new ValueConverter<List<EmailRecipients>, string>(
                    r => System.Text.Json.JsonSerializer.Serialize(r, PolicyJson),
                    s => System.Text.Json.JsonSerializer.Deserialize<List<EmailRecipients>>(s, PolicyJson) ?? new List<EmailRecipients>()),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<EmailRecipients>>(
                    (a, b) => ReferenceEquals(a, b), r => r.Count, r => r));
        });

        modelBuilder.Entity<DepartmentEmail>(e =>
        {
            e.HasKey(x => x.DepartmentId);
            e.HasOne<Department>().WithOne().HasForeignKey<DepartmentEmail>(x => x.DepartmentId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.LastFailure).HasConversion<string>().HasMaxLength(40);
        });

        modelBuilder.Entity<EmailNotification>(e =>
        {
            e.HasKey(x => new { x.RecipientsId, x.Kind, x.ItemId });
            e.Property(x => x.Kind).HasMaxLength(40);
        });

        modelBuilder.Entity<SetupSession>(e =>
        {
            e.Property(x => x.OpeningNonce).HasMaxLength(Domain.Entities.SignInSettings.MaxSetupNonceLength);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        modelBuilder.Entity<SetupTest>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(SetupTest.MaxReasonLength);
            e.Property(x => x.Result).HasColumnType("jsonb");
            e.HasIndex(x => x.MarkerHash).IsUnique();
            // A session's tests go with it, so no typed candidate secret outlives its opening.
            e.HasOne<SetupSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UsageRecord>(e =>
        {
            e.Property(x => x.RunId).HasMaxLength(100);
            e.Property(x => x.Step).HasMaxLength(100);
            e.Property(x => x.RequestId).HasMaxLength(64);
            e.Property(x => x.RequestedModel).HasMaxLength(200);
            e.Property(x => x.ProviderName).HasMaxLength(100);
            e.Property(x => x.UpstreamModel).HasMaxLength(200);
            e.Property(x => x.CostUsd).HasPrecision(18, 8);
            e.Property(x => x.AudioSeconds).HasPrecision(12, 3);
            e.Property(x => x.Megapixels).HasPrecision(18, 6);
            e.Property(x => x.Endpoint).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.PiiActionApplied).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.PiiCategories).HasMaxLength(200);
            e.Property(x => x.GuardFlags).HasMaxLength(200);
            e.Property(x => x.ErrorCode).HasMaxLength(50);
            e.Property(x => x.RoutingRuleName).HasMaxLength(200);
            e.Property(x => x.RecordedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.RequestId);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => new { x.VirtualKeyId, x.Timestamp });
            e.HasIndex(x => new { x.TeamId, x.Timestamp });
            e.HasIndex(x => new { x.DepartmentId, x.Timestamp });
            // PII incidents report: only the few requests in which PII was found.
            e.HasIndex(x => x.Timestamp, "IX_UsageRecords_Timestamp_Pii").HasFilter("\"PiiCategories\" IS NOT NULL");
        });

        modelBuilder.Entity<UsageMonthlyTotal>(e =>
        {
            e.Property(x => x.RequestedModel).HasMaxLength(200);
            e.Property(x => x.ProviderName).HasMaxLength(100);
            e.Property(x => x.CostUsd).HasPrecision(18, 8);
            e.Property(x => x.AudioSeconds).HasPrecision(14, 3);
            e.Property(x => x.Megapixels).HasPrecision(18, 6);
            e.Property(x => x.Endpoint).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => new { x.MonthStart, x.DepartmentId });
            e.HasIndex(x => new { x.VirtualKeyId, x.MonthStart });
            e.HasIndex(x => new { x.TeamId, x.MonthStart });
        });

        modelBuilder.Entity<AuditLogEntry>(e =>
        {
            e.ToTable("AuditLog");
            e.Property(x => x.Actor).HasMaxLength(200);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.EntityType).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.ActorRoles).HasMaxLength(200);
            e.Property(x => x.ActorDepartments).HasMaxLength(1000);
            e.Property(x => x.SourceAddress).HasMaxLength(64);
            e.Property(x => x.SessionId).HasMaxLength(64);
            e.Property(x => x.RequestId).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(200);
            e.Property(x => x.RecordedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.Timestamp);
        });

        modelBuilder.Entity<AlertEvent>(e =>
        {
            e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SpentUsd).HasPrecision(18, 2);
            e.Property(x => x.LimitUsd).HasPrecision(18, 2);
            e.HasIndex(x => new { x.BudgetId, x.PeriodStart, x.ThresholdPercent }).IsUnique();
        });

        modelBuilder.Entity<AuthFailure>(e =>
        {
            e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Endpoint).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.KeyPrefix).HasMaxLength(20);
            e.Property(x => x.SourceAddress).HasMaxLength(64);
            e.Property(x => x.RecordedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.LastSeen);
            e.HasIndex(x => new { x.VirtualKeyId, x.LastSeen });
        });

        modelBuilder.Entity<FailedAttempt>(e =>
        {
            e.Property(x => x.ProviderName).HasMaxLength(100);
            e.Property(x => x.UpstreamModel).HasMaxLength(200);
            e.Property(x => x.Cause).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.LastSeen);
        });

        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(t => t.ClrType.IsAssignableTo(typeof(IVersioned))).ToList())
        {
            VersionColumn(modelBuilder.Entity(type.ClrType).Property<int>(nameof(IVersioned.Version)));
        }
    }

    /// <summary>
    /// Raised by the admin API (<see cref="IVersioned"/>); a save that read an older version fails. Rows saved by a release that does
    /// not know the column keep what they have.
    /// </summary>
    private static void VersionColumn(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<int> property) =>
        property.HasDefaultValue(0).IsConcurrencyToken();

    private static readonly System.Text.Json.JsonSerializerOptions PolicyJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>A <see cref="RequestPolicy"/> as one jsonb column, compared by content (its dictionaries are not values).</summary>
    private static void PolicyColumn(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<RequestPolicy?> property) =>
        property.HasColumnType("jsonb").HasConversion(
            new ValueConverter<RequestPolicy?, string?>(p => SerializePolicy(p), s => DeserializePolicy(s)),
            new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<RequestPolicy?>(
                (a, b) => SerializePolicy(a) == SerializePolicy(b),
                p => (SerializePolicy(p) ?? string.Empty).GetHashCode(StringComparison.Ordinal),
                p => DeserializePolicy(SerializePolicy(p))));

    private static string? SerializePolicy(RequestPolicy? policy) =>
        policy is null || policy.IsEmpty ? null : System.Text.Json.JsonSerializer.Serialize(policy, PolicyJson);

    private static RequestPolicy? DeserializePolicy(string? json) =>
        json is null ? null : System.Text.Json.JsonSerializer.Deserialize<RequestPolicy>(json, PolicyJson);
}

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence.Configurations;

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

        // How each table is stored is said in Configurations/, one class per entity.
        modelBuilder.ApplyConfiguration(new DepartmentConfiguration());
        modelBuilder.ApplyConfiguration(new TeamConfiguration());
        modelBuilder.ApplyConfiguration(new VirtualKeyConfiguration());
        modelBuilder.ApplyConfiguration(new IntegrationConfiguration());
        modelBuilder.ApplyConfiguration(new DataApiKeyConfiguration());
        modelBuilder.ApplyConfiguration(new ProviderAccountConfiguration());
        modelBuilder.ApplyConfiguration(new ModelDeploymentConfiguration());
        modelBuilder.ApplyConfiguration(new ModelPriceConfiguration());
        modelBuilder.ApplyConfiguration(new RouteAliasConfiguration());
        modelBuilder.ApplyConfiguration(new RouteTargetConfiguration());
        modelBuilder.ApplyConfiguration(new RoutingRuleConfiguration());
        modelBuilder.ApplyConfiguration(new RoutingRuleTargetConfiguration());
        modelBuilder.ApplyConfiguration(new BudgetConfiguration());
        modelBuilder.ApplyConfiguration(new GatewaySettingsConfiguration());
        modelBuilder.ApplyConfiguration(new BrandingConfiguration());
        modelBuilder.ApplyConfiguration(new SignInSettingsConfiguration());
        modelBuilder.ApplyConfiguration(new EmailSettingsConfiguration());
        modelBuilder.ApplyConfiguration(new DepartmentEmailConfiguration());
        modelBuilder.ApplyConfiguration(new EmailNotificationConfiguration());
        modelBuilder.ApplyConfiguration(new SetupSessionConfiguration());
        modelBuilder.ApplyConfiguration(new SetupTestConfiguration());
        modelBuilder.ApplyConfiguration(new UsageRecordConfiguration());
        modelBuilder.ApplyConfiguration(new UsageMonthlyTotalConfiguration());
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new AlertEventConfiguration());
        modelBuilder.ApplyConfiguration(new AuthFailureConfiguration());
        modelBuilder.ApplyConfiguration(new FailedAttemptConfiguration());

        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(t => t.ClrType.IsAssignableTo(typeof(IVersioned))).ToList())
        {
            Columns.Version(modelBuilder.Entity(type.ClrType).Property<int>(nameof(IVersioned.Version)));
        }
    }
}

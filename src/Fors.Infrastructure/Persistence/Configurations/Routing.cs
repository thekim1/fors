using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class RoutingRuleConfiguration : IEntityTypeConfiguration<RoutingRule>
{
    public void Configure(EntityTypeBuilder<RoutingRule> e)
    {
        e.Property(x => x.Name).HasMaxLength(200);
        e.Property(x => x.Description).HasMaxLength(1000);
        e.Property(x => x.Condition).HasMaxLength(2000);
        e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
        e.HasIndex(x => new { x.Scope, x.Priority });
        e.HasMany(x => x.Targets).WithOne().HasForeignKey(x => x.RoutingRuleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RoutingRuleTargetConfiguration : IEntityTypeConfiguration<RoutingRuleTarget>
{
    public void Configure(EntityTypeBuilder<RoutingRuleTarget> e) =>
        e.Property(x => x.Model).HasMaxLength(200);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public void Configure(EntityTypeBuilder<Budget> e)
    {
        e.Property(x => x.LimitUsd).HasPrecision(18, 2);
        e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.Period).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.Unit).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BudgetUnit.Usd); // existing budgets count USD
        e.Property(x => x.Residency).HasConversion<string>().HasMaxLength(20);
        e.HasIndex(x => new { x.Scope, x.ScopeId });
    }
}

internal sealed class AlertEventConfiguration : IEntityTypeConfiguration<AlertEvent>
{
    public void Configure(EntityTypeBuilder<AlertEvent> e)
    {
        e.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.SpentUsd).HasPrecision(18, 2);
        e.Property(x => x.LimitUsd).HasPrecision(18, 2);
        e.HasIndex(x => new { x.BudgetId, x.PeriodStart, x.ThresholdPercent }).IsUnique();
    }
}

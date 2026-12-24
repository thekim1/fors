using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class UsageRecordConfiguration : IEntityTypeConfiguration<UsageRecord>
{
    public void Configure(EntityTypeBuilder<UsageRecord> e)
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
    }
}

internal sealed class UsageMonthlyTotalConfiguration : IEntityTypeConfiguration<UsageMonthlyTotal>
{
    public void Configure(EntityTypeBuilder<UsageMonthlyTotal> e)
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
    }
}

internal sealed class FailedAttemptConfiguration : IEntityTypeConfiguration<FailedAttempt>
{
    public void Configure(EntityTypeBuilder<FailedAttempt> e)
    {
        e.Property(x => x.ProviderName).HasMaxLength(100);
        e.Property(x => x.UpstreamModel).HasMaxLength(200);
        e.Property(x => x.Cause).HasConversion<string>().HasMaxLength(30);
        e.HasIndex(x => x.LastSeen);
    }
}

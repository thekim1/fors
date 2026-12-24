using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> e)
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
    }
}

internal sealed class AuthFailureConfiguration : IEntityTypeConfiguration<AuthFailure>
{
    public void Configure(EntityTypeBuilder<AuthFailure> e)
    {
        e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.Endpoint).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.KeyPrefix).HasMaxLength(20);
        e.Property(x => x.SourceAddress).HasMaxLength(64);
        e.Property(x => x.RecordedAt).HasDefaultValueSql("now()");
        e.HasIndex(x => x.LastSeen);
        e.HasIndex(x => new { x.VirtualKeyId, x.LastSeen });
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class VirtualKeyConfiguration : IEntityTypeConfiguration<VirtualKey>
{
    public void Configure(EntityTypeBuilder<VirtualKey> e)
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
        e.Property(x => x.ContentGuardPolicy).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ContentGuardPolicy.Off);
        Columns.Policy(e.Property(x => x.RequestPolicy));
        e.Property(x => x.IntegrationRole).HasConversion<string>().HasMaxLength(20).HasDefaultValue(IntegrationRole.None);
        e.HasOne(x => x.Integration).WithMany().HasForeignKey(x => x.IntegrationId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.IntegrationId);
        e.Ignore(x => x.AssignedKeys);
        e.Ignore(x => x.OwnAllowedResidencies);
        e.Ignore(x => x.NoCommonResidency);
        e.Ignore(x => x.Organisation);
    }
}

internal sealed class IntegrationConfiguration : IEntityTypeConfiguration<Integration>
{
    public void Configure(EntityTypeBuilder<Integration> e)
    {
        e.Property(x => x.Name).HasMaxLength(100);
        e.Property(x => x.Description).HasMaxLength(1000);
        e.Property(x => x.CreatedBy).HasMaxLength(200);
        e.HasIndex(x => x.Name).IsUnique();
        e.HasOne(x => x.OwnerTeam).WithMany().HasForeignKey(x => x.OwnerTeamId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DataApiKeyConfiguration : IEntityTypeConfiguration<DataApiKey>
{
    public void Configure(EntityTypeBuilder<DataApiKey> e)
    {
        e.Property(x => x.Name).HasMaxLength(200);
        e.Property(x => x.Description).HasMaxLength(1000);
        e.Property(x => x.Prefix).HasMaxLength(20);
        e.Property(x => x.KeyHash).HasMaxLength(64);
        e.Property(x => x.CreatedBy).HasMaxLength(200);
        e.HasIndex(x => x.KeyHash).IsUnique();
        e.HasIndex(x => x.Name).IsUnique();
    }
}

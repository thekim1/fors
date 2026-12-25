using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class ProviderAccountConfiguration : IEntityTypeConfiguration<ProviderAccount>
{
    public void Configure(EntityTypeBuilder<ProviderAccount> e)
    {
        e.Property(x => x.Name).HasMaxLength(100);
        e.Property(x => x.DisplayName).HasMaxLength(200);
        e.Property(x => x.BaseUrl).HasMaxLength(500);
        e.Property(x => x.EncryptedCredential).HasMaxLength(ProviderAccount.MaxEncryptedCredentialLength);
        e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.AuthMode).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.Residency).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.ModelsCheckError).HasMaxLength(500);
        e.Ignore(x => x.SupportedCapabilities);
        e.HasIndex(x => x.Name).IsUnique();
        e.HasMany(x => x.Deployments).WithOne(x => x.ProviderAccount).HasForeignKey(x => x.ProviderAccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ModelDeploymentConfiguration : IEntityTypeConfiguration<ModelDeployment>
{
    public void Configure(EntityTypeBuilder<ModelDeployment> e)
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
    }
}

internal sealed class ModelPriceConfiguration : IEntityTypeConfiguration<ModelPrice>
{
    public void Configure(EntityTypeBuilder<ModelPrice> e)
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
    }
}

internal sealed class RouteAliasConfiguration : IEntityTypeConfiguration<RouteAlias>
{
    public void Configure(EntityTypeBuilder<RouteAlias> e)
    {
        e.Property(x => x.Name).HasMaxLength(200);
        e.Property(x => x.Description).HasMaxLength(1000);
        e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        e.HasIndex(x => x.Name).IsUnique();
        e.HasMany(x => x.Targets).WithOne().HasForeignKey(x => x.RouteAliasId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RouteTargetConfiguration : IEntityTypeConfiguration<RouteTarget>
{
    public void Configure(EntityTypeBuilder<RouteTarget> e) =>
        e.HasOne(x => x.ModelDeployment).WithMany().HasForeignKey(x => x.ModelDeploymentId).OnDelete(DeleteBehavior.Restrict);
}

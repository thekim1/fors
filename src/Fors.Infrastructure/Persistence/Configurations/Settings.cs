using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Fors.Domain.Entities;
using Fors.Domain.Pii;
using Fors.Domain.Usage;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class GatewaySettingsConfiguration : IEntityTypeConfiguration<GatewaySettings>
{
    public void Configure(EntityTypeBuilder<GatewaySettings> e)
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
        Columns.Version(e.Property(x => x.NetworkVersion));
        Columns.Version(e.Property(x => x.PiiVersion));
        Columns.Version(e.Property(x => x.RetentionVersion));
        e.Property(x => x.RetentionLastRunError).HasMaxLength(500);
        // Replaced as a whole, never changed in place. The defaults let app-roles.sql make the row without naming them.
        e.Property(x => x.PiiFilters).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
            new ValueConverter<List<PiiFilter>, string>(
                f => JsonSerializer.Serialize(f, Columns.Json),
                s => JsonSerializer.Deserialize<List<PiiFilter>>(s, Columns.Json) ?? new List<PiiFilter>()),
            new ValueComparer<List<PiiFilter>>(
                (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                f => f.Count,
                f => f.ToList()));
        e.Property(x => x.PiiExceptions).HasDefaultValueSql("ARRAY[]::text[]");
    }
}

internal sealed class BrandingConfiguration : IEntityTypeConfiguration<Branding>
{
    public void Configure(EntityTypeBuilder<Branding> e)
    {
        e.ToTable("Branding", t =>
        {
            t.HasCheckConstraint("CK_Branding_Singleton", $"\"Id\" = {Branding.SingletonId}");
            t.HasCheckConstraint("CK_Branding_LogoSize", $"\"Logo\" IS NULL OR octet_length(\"Logo\") <= {Branding.MaxLogoBytes}");
        });
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.OrganisationName).HasMaxLength(Branding.MaxOrganisationNameLength).HasDefaultValue(Branding.DefaultOrganisationName);
        e.Property(x => x.LogoContentType).HasMaxLength(50);
    }
}

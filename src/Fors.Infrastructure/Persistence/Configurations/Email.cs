using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Fors.Domain;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class EmailSettingsConfiguration : IEntityTypeConfiguration<EmailSettings>
{
    public void Configure(EntityTypeBuilder<EmailSettings> e)
    {
        e.ToTable("EmailSettings", t => t.HasCheckConstraint("CK_EmailSettings_Singleton", $"\"Id\" = {EmailSettings.SingletonId}"));
        e.Property(x => x.Id).ValueGeneratedNever();
        // The defaults let app-roles.sql make the row without naming the columns.
        e.Property(x => x.Host).HasMaxLength(EmailSettings.MaxHostLength).HasDefaultValue("");
        e.Property(x => x.Port).HasDefaultValue(587).HasSentinel(587);
        e.Property(x => x.Security).HasConversion<string>().HasMaxLength(20).HasDefaultValue(EmailSecurity.StartTls);
        e.Property(x => x.UserName).HasMaxLength(EmailSettings.MaxUserNameLength);
        e.Property(x => x.EncryptedPassword).HasMaxLength(EmailSettings.MaxEncryptedPasswordLength);
        e.Property(x => x.FromAddress).HasMaxLength(EmailAddresses.MaxLength).HasDefaultValue("");
        e.Property(x => x.ConsoleUrl).HasMaxLength(EmailSettings.MaxConsoleUrlLength);
        e.Property(x => x.Enabled).HasDefaultValue(false);
        e.Property(x => x.LastFailure).HasConversion<string>().HasMaxLength(40);
        // Replaced as a whole, never changed in place.
        e.Property(x => x.Recipients).HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
            new ValueConverter<List<EmailRecipients>, string>(
                r => JsonSerializer.Serialize(r, Columns.Json),
                s => JsonSerializer.Deserialize<List<EmailRecipients>>(s, Columns.Json) ?? new List<EmailRecipients>()),
            new ValueComparer<List<EmailRecipients>>(
                (a, b) => ReferenceEquals(a, b), r => r.Count, r => r));
    }
}

internal sealed class DepartmentEmailConfiguration : IEntityTypeConfiguration<DepartmentEmail>
{
    public void Configure(EntityTypeBuilder<DepartmentEmail> e)
    {
        e.HasKey(x => x.DepartmentId);
        e.HasOne<Department>().WithOne().HasForeignKey<DepartmentEmail>(x => x.DepartmentId).OnDelete(DeleteBehavior.Cascade);
        e.Property(x => x.LastFailure).HasConversion<string>().HasMaxLength(40);
    }
}

internal sealed class EmailNotificationConfiguration : IEntityTypeConfiguration<EmailNotification>
{
    public void Configure(EntityTypeBuilder<EmailNotification> e)
    {
        e.HasKey(x => new { x.RecipientsId, x.Kind, x.ItemId });
        e.Property(x => x.Kind).HasMaxLength(40);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence.Configurations;

internal sealed class SignInSettingsConfiguration : IEntityTypeConfiguration<SignInSettings>
{
    public void Configure(EntityTypeBuilder<SignInSettings> e)
    {
        e.ToTable("SignInSettings", t => t.HasCheckConstraint("CK_SignInSettings_Singleton", $"\"Id\" = {SignInSettings.SingletonId}"));
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Authority).HasMaxLength(SignInSettings.MaxAuthorityLength);
        e.Property(x => x.ClientId).HasMaxLength(SignInSettings.MaxValueLength);
        e.Property(x => x.RoleClaim).HasMaxLength(SignInSettings.MaxValueLength);
        e.Property(x => x.DepartmentClaim).HasMaxLength(SignInSettings.MaxValueLength);
        e.Property(x => x.TeamClaim).HasMaxLength(SignInSettings.MaxValueLength);
        e.Property(x => x.GroupClaim).HasMaxLength(SignInSettings.MaxValueLength);
        e.Property(x => x.EncryptedClientSecret).HasMaxLength(SignInSettings.MaxEncryptedClientSecretLength);
        e.Property(x => x.SetupNonce).HasMaxLength(SignInSettings.MaxSetupNonceLength);
        e.Property(x => x.SetupReopenConsumed).HasMaxLength(SignInSettings.MaxSetupReopenLength);
    }
}

internal sealed class SetupSessionConfiguration : IEntityTypeConfiguration<SetupSession>
{
    public void Configure(EntityTypeBuilder<SetupSession> e)
    {
        e.Property(x => x.OpeningNonce).HasMaxLength(SignInSettings.MaxSetupNonceLength);
        e.HasIndex(x => x.TokenHash).IsUnique();
    }
}

internal sealed class SetupTestConfiguration : IEntityTypeConfiguration<SetupTest>
{
    public void Configure(EntityTypeBuilder<SetupTest> e)
    {
        e.Property(x => x.Reason).HasMaxLength(SetupTest.MaxReasonLength);
        e.Property(x => x.Result).HasColumnType("jsonb");
        e.HasIndex(x => x.MarkerHash).IsUnique();
        // A session's tests go with it, so no typed candidate secret outlives its opening.
        e.HasOne<SetupSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}

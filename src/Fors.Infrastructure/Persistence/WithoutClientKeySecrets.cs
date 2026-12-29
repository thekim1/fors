using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Fors.Domain.Entities;

namespace Fors.Infrastructure.Persistence;

/// <summary>
/// The model for a service that authenticates client keys but never reveals them: without
/// <see cref="VirtualKey.EncryptedSecret"/>, so no query of it reads the column, whatever it selects. Its database role then
/// needs no right to the column (deploy/postgres/app-roles.sql).
/// </summary>
public sealed class WithoutClientKeySecrets(ModelCustomizerDependencies dependencies) : RelationalModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.Customize(modelBuilder, context);
        modelBuilder.Entity<VirtualKey>().Ignore(k => k.EncryptedSecret);
    }

    /// <summary>Applies this model to <paramref name="options"/>.</summary>
    public static void Use(DbContextOptionsBuilder options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ReplaceService<IModelCustomizer, WithoutClientKeySecrets>();
        // It would warn that the property is left out, which is the point.
        options.ConfigureWarnings(w => w.Ignore(CoreEventId.MappedPropertyIgnoredWarning));
    }
}

using Microsoft.EntityFrameworkCore;
using Fors.Infrastructure.Persistence;

namespace Fors.MigrationService;

/// <summary>
/// The service roles' privileges (<c>deploy/postgres/app-roles.sql</c>), applied after every migration. The file is part of this
/// image, so the grants always fit the schema this version just created: a deployment that updates only its images, not its
/// stack file, would otherwise apply the grants of an earlier version.
/// </summary>
public static partial class DatabaseRoles
{
    /// <summary>The grants of this version.</summary>
    public static string Sql { get; } = Read();

    /// <summary>
    /// Applies <see cref="Sql"/>. <paramref name="deployedFile"/> is the copy that the deployment files mount for versions up to
    /// 0.15.1, which read the grants from there; it is only compared, and a difference is logged.
    /// </summary>
    public static async Task ApplyAsync(GatewayDbContext db, string deployedFile, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (File.Exists(deployedFile) && Normalize(await File.ReadAllTextAsync(deployedFile, cancellationToken)) != Normalize(Sql))
        {
            LogOtherFile(logger, deployedFile);
        }

        await db.Database.ExecuteSqlRawAsync(Sql, cancellationToken);
        LogApplied(logger);
    }

    private static string Normalize(string sql) => sql.ReplaceLineEndings("\n").Trim();

    private static string Read()
    {
        using var stream = typeof(DatabaseRoles).Assembly.GetManifestResourceStream("app-roles.sql")
            ?? throw new InvalidOperationException("app-roles.sql is not embedded in the migration service.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database role grants applied")]
    private static partial void LogApplied(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{File} is not the role grants of this version and is not used: the stack or deployment files are from another version. Update them too")]
    private static partial void LogOtherFile(ILogger logger, string file);
}

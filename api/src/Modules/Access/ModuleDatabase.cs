using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Access;

public static class ModuleDatabase
{
    /// <summary>The settings that all modules share. Each module has its own schema and migration history.</summary>
    public static void UseModuleDatabase(this DbContextOptionsBuilder options, string connectionString, string schema) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("migrations", schema))
            // These failures also throw, and the host logs each exception once.
            .ConfigureWarnings(warnings => warnings.Log(
                (RelationalEventId.ConnectionError, LogLevel.Debug),
                (RelationalEventId.CommandError, LogLevel.Debug),
                (RelationalEventId.TransactionError, LogLevel.Debug),
                (CoreEventId.QueryIterationFailed, LogLevel.Debug),
                (CoreEventId.SaveChangesFailed, LogLevel.Debug),
                // Expected when two tabs save the same response. The caller handles it.
                (CoreEventId.OptimisticConcurrencyException, LogLevel.Debug)));

    /// <summary>PostgreSQL keeps microseconds. The first answer about a time must show it like all later ones.</summary>
    public static DateTimeOffset AsStored(this DateTimeOffset time) =>
        time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMicrosecond));

    /// <summary>Any number that no other lock in this database uses.</summary>
    private const long MigrationLockId = 7_301_944_120_552;

    /// <summary>
    /// Applies the migrations of one module. Two instances can start a release at the same time. The lock of EF Core
    /// ends after each migration, so without this one both can run the second migration.
    /// </summary>
    public static async Task MigrateAloneAsync(this DbContext database, CancellationToken cancellationToken)
    {
        // The lock belongs to the connection, and closing the connection releases it.
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock({MigrationLockId})", cancellationToken);
            await database.Database.MigrateAsync(cancellationToken);
            await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({MigrationLockId})", cancellationToken);
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }
    }
}

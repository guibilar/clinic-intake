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
}

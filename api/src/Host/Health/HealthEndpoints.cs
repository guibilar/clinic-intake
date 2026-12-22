using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace ClinicIntake.Host.Health;

internal static class HealthEndpoints
{
    public static void AddDatabaseHealth(this IServiceCollection services, string connectionString) =>
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "database", _ => new DatabaseHealthCheck(connectionString), HealthStatus.Unhealthy, tags: null,
            timeout: TimeSpan.FromSeconds(3)));

    public static void MapHealth(this IEndpointRouteBuilder endpoints)
    {
        // Live: the process runs. A database outage must not cause a restart.
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        endpoints.MapHealthChecks("/health/ready");
    }
}

internal sealed class DatabaseHealthCheck(string connectionString) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or OperationCanceledException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, exception: exception);
        }
    }
}

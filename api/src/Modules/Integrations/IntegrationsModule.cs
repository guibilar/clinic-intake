using System.Diagnostics;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Integrations.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicIntake.Modules.Integrations;

/// <summary>
/// Everything that calls another system: the medication search and the deliveries to the health record. A failure
/// there never stops a save or a submission.
/// </summary>
public static class IntegrationsModule
{
    public static IServiceCollection AddIntegrationsModule(
        this IServiceCollection services, string connectionString, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<IntegrationsOptions>().Bind(configuration)
            .Validate(
                options => new[] { options.MedicationSearchUrl, options.HealthRecordUrl, options.SimulatorUrl }.All(url =>
                    url is null or { IsAbsoluteUri: true, Scheme: "http" or "https", AbsolutePath: [.., '/'], Query: "" }),
                "The addresses of external services must be complete and end with a slash.")
            .Validate(options => options.MedicationSearchesPerSecond > 0, "The medication search needs a budget.")
            .ValidateOnStart();
        services
            .AddServiceClient(ServiceNames.MedicationSearch, maxConnections: 10, maxAnswerBytes: 1024 * 1024)
            .AddServiceClient(ServiceNames.HealthRecord, maxConnections: 8, maxAnswerBytes: 1024 * 1024);
        return services
            .AddDbContext<IntegrationsDbContext>(options => IntegrationsDbContext.Configure(options, connectionString))
            .AddSingleton<IMedicationSearch, RxNormSearch>()
            .AddSingleton<IHealthRecord, FhirHealthRecord>()
            .AddSingleton<LookupMemory>()
            .AddSingleton<IDeliveryOutbox, DeliveryOutbox>()
            .AddScoped<ServiceTargets>()
            .AddScoped<MedicationLookup>()
            .AddScoped<DeliverySender>()
            .AddSingleton<DeliveryWorker>()
            .AddHostedService(provider => provider.GetRequiredService<DeliveryWorker>());
    }

    /// <summary>Each service has its own connections and limits, so a slow one cannot use those of the other.</summary>
    private static IServiceCollection AddServiceClient(
        this IServiceCollection services, string name, int maxConnections, int maxAnswerBytes)
    {
        services.AddHttpClient(name, client =>
            {
                client.MaxResponseContentBufferSize = maxAnswerBytes;
                // ExternalService sets a limit for each call.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                MaxConnectionsPerServer = maxConnections,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AllowAutoRedirect = false,
                UseCookies = false,
                // Our trace IDs are not the business of another system.
                ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
            })
            // They write the address of each request, and it has the search text of a patient.
            .RemoveAllLoggers();
        return services;
    }

    public static IEndpointRouteBuilder MapIntegrationsModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/lookups/medications", MedicationLookup.SearchAsync)
            .WithName("searchMedications")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        var admin = endpoints.MapGroup("/api/admin").RequireAuthorization(StaffRoles.Admin);
        admin.MapGet("/deliveries", IntegrationEndpoints.ListAsync).WithName("listDeliveries");
        admin.MapPost("/deliveries/{id:guid}/retry", IntegrationEndpoints.RetryAsync)
            .WithName("retryDelivery")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        admin.MapGet("/integrations", IntegrationEndpoints.GetStateAsync).WithName("getIntegrations");
        admin.MapPut("/integrations/{name}/simulator-mode", IntegrationEndpoints.SetModeAsync)
            .WithName("setSimulatorMode")
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.MigrateAloneAsync(cancellationToken);
    }

    public static async Task DeleteWorkspaceAsync(string connectionString, Guid id, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.Deliveries.Where(delivery => delivery.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await database.SimulatorModes.Where(mode => mode.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Deletes the stored search results that expired before this time.</summary>
    public static async Task DeleteExpiredAsync(
        string connectionString, DateTimeOffset before, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.CachedLookups.Where(lookup => lookup.ExpiresAt < before).ExecuteDeleteAsync(cancellationToken);
    }

    private static IntegrationsDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<IntegrationsDbContext>();
        IntegrationsDbContext.Configure(options, connectionString);
        return new IntegrationsDbContext(options.Options);
    }
}

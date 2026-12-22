using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Modules.Access;

/// <summary>Workspaces, staff, and roles.</summary>
public static class AccessModule
{
    public static IServiceCollection AddAccessModule(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<AccessDbContext>(options => AccessDbContext.Configure(options, connectionString));

    public static IEndpointRouteBuilder MapAccessModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/workspace", GetWorkspaceAsync);
        return endpoints;
    }

    /// <summary>Applies the module's migrations. Needs the owner role, not the application role.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<AccessDbContext>();
        AccessDbContext.Configure(options, connectionString);
        await using var database = new AccessDbContext(options.Options);
        await database.Database.MigrateAsync(cancellationToken);
    }

    // Until sessions exist (phase 3), every request belongs to the seeded workspace.
    private static async Task<Results<Ok<WorkspaceResponse>, NotFound>> GetWorkspaceAsync(
        AccessDbContext database, CancellationToken cancellationToken)
    {
        var workspace = await database.Workspaces
            .AsNoTracking()
            .Where(candidate => candidate.Id == Workspace.SeededId)
            .Select(candidate => new WorkspaceResponse(candidate.Name))
            .SingleOrDefaultAsync(cancellationToken);

        return workspace is null ? TypedResults.NotFound() : TypedResults.Ok(workspace);
    }
}

public sealed record WorkspaceResponse(string Name);

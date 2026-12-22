using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicIntake.Modules.Access;

/// <summary>Workspaces, staff, and roles.</summary>
public static class AccessModule
{
    public static Guid SeededWorkspaceId => Workspace.SeededId;

    public static IServiceCollection AddAccessModule(
        this IServiceCollection services, string connectionString, bool secureCookies)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddAuthentication(StaffAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, StaffAuthentication>(StaffAuthentication.SchemeName, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(StaffRoles.Admin, policy => policy.RequireRole(StaffRoles.Admin))
            .AddPolicy(StaffRoles.Clinician, policy => policy.RequireRole(StaffRoles.Clinician));
        return services
            .AddDbContext<AccessDbContext>(options => AccessDbContext.Configure(options, connectionString))
            .AddHttpContextAccessor()
            .AddSingleton(new CookieSettings(secureCookies))
            .AddSingleton<PasswordCheck>()
            .AddSingleton<AccessEvents>()
            .AddSingleton<ICurrentStaff, CurrentStaff>()
            .AddSingleton<ICurrentWorkspace, SeededWorkspace>();
    }

    public static IEndpointRouteBuilder MapAccessModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/workspace", GetWorkspaceAsync)
            .WithName("getWorkspace")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);
        endpoints.MapPost("/api/staff/session", StaffEndpoints.SignInAsync)
            .WithName("signIn")
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(1024))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        endpoints.MapGet("/api/staff/session", StaffEndpoints.GetSession).WithName("getStaffSession").AllowAnonymous();
        endpoints.MapDelete("/api/staff/session", StaffEndpoints.SignOutAsync).WithName("signOut").AllowAnonymous();
        return endpoints;
    }

    /// <summary>Applies the module's migrations. Needs the owner role, not the application role.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<AccessDbContext>();
        AccessDbContext.Configure(options, connectionString);
        await using var database = new AccessDbContext(options.Options);
        await database.MigrateAloneAsync(cancellationToken);
    }

    /// <summary>
    /// Creates one admin and one clinician with this password, or gives them the password when they exist. Only for a
    /// demo or a development machine.
    /// </summary>
    public static async Task SeedStaffAsync(
        string connectionString, Guid workspaceId, string password, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<AccessDbContext>();
        AccessDbContext.Configure(options, connectionString);
        await using var database = new AccessDbContext(options.Options);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two instances can start a release at the same time.
        await database.Database.ExecuteSqlAsync(
            $"SELECT id FROM access.workspace WHERE id = {workspaceId} FOR UPDATE", cancellationToken);
        foreach (var (name, role) in new[] { ("Demo admin", StaffRoles.Admin), ("Demo clinician", StaffRoles.Clinician) })
        {
            var email = $"{role}@example.org";
            var member = await database.Staff.SingleOrDefaultAsync(
                staff => staff.WorkspaceId == workspaceId && staff.Email == email, cancellationToken);
            if (member is null)
            {
                member = new StaffMember
                {
                    Id = Guid.CreateVersion7(),
                    WorkspaceId = workspaceId,
                    Email = email,
                    Name = name,
                    Role = role,
                };
                database.Staff.Add(member);
            }
            if (member.PasswordHash == "" || !PasswordCheck.IsCorrect(member, password))
            {
                member.PasswordHash = PasswordCheck.Hash(password);
                await database.StaffSessions.Where(session => session.StaffId == member.Id)
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<Results<Ok<WorkspaceResponse>, NotFound>> GetWorkspaceAsync(
        AccessDbContext database, ICurrentWorkspace current, CancellationToken cancellationToken)
    {
        var workspace = await database.Workspaces
            .AsNoTracking()
            .Where(candidate => candidate.Id == current.Id)
            .Select(candidate => new WorkspaceResponse(candidate.Name))
            .SingleOrDefaultAsync(cancellationToken);

        return workspace is null ? TypedResults.NotFound() : TypedResults.Ok(workspace);
    }
}

public sealed record WorkspaceResponse(string Name);

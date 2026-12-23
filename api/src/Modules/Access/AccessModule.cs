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
        this IServiceCollection services, string connectionString, DemoOptions demo, bool secureCookies)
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
            .AddScoped<StaffSessions>()
            .AddSingleton(demo)
            .AddSingleton(WorkspaceLimits.Of(demo))
            .AddSingleton<DemoLimiter>()
            .AddSingleton<DemoEvents>()
            .AddCurrentWorkspace(demo);
    }

    private static IServiceCollection AddCurrentWorkspace(this IServiceCollection services, DemoOptions demo) =>
        demo.Workspaces
            ? services.AddSingleton<ICurrentWorkspace, VisitorsWorkspace>()
            : services.AddSingleton<ICurrentWorkspace, SeededWorkspace>();

    /// <summary>Before the authentication, because an account belongs to a workspace.</summary>
    public static void UseVisitorWorkspaces(this IApplicationBuilder app)
    {
        if (app.ApplicationServices.GetRequiredService<DemoOptions>().Workspaces)
        {
            app.Use(next => context => VisitorWorkspaces.ResolveAsync(context, next));
        }
    }

    public static IEndpointRouteBuilder MapAccessModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/workspace", GetWorkspaceAsync)
            .WithName("getWorkspace")
            .AllowAnonymous()
            .WithMetadata(WorkspaceOptional.Instance);
        endpoints.MapPost("/api/staff/session", StaffEndpoints.SignInAsync)
            .WithName("signIn")
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(1024))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        endpoints.MapGet("/api/staff/session", StaffEndpoints.GetSession).WithName("getStaffSession").AllowAnonymous();
        endpoints.MapDelete("/api/staff/session", StaffEndpoints.SignOutAsync).WithName("signOut").AllowAnonymous();
        MapDemo(endpoints.MapGroup("/api/demo").AllowAnonymous().WithMetadata(WorkspaceOptional.Instance));
        return endpoints;
    }

    private static void MapDemo(RouteGroupBuilder demo)
    {
        demo.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<DemoOptions>().Workspaces
                ? await next(context)
                : Problems.NotFound());
        demo.MapPost("/workspace", DemoEndpoints.CreateAsync)
            .WithName("createWorkspace")
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        demo.MapDelete("/workspace", DemoEndpoints.EndAsync).WithName("endWorkspace");
        demo.MapPost("/staff-session", DemoEndpoints.SwitchRoleAsync)
            .WithName("switchRole")
            .WithMetadata(new RequestSizeLimitAttribute(1024))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    /// <summary>Applies the module's migrations. Needs the owner role, not the application role.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.MigrateAloneAsync(cancellationToken);
    }

    /// <summary>
    /// Creates one admin and one clinician with this password, or gives them the password when they exist. Only for a
    /// demo or a development machine.
    /// </summary>
    public static async Task SeedStaffAsync(
        string connectionString, Guid workspaceId, string password, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two instances can start a release at the same time.
        await database.Database.ExecuteSqlAsync(
            $"SELECT id FROM access.workspace WHERE id = {workspaceId} FOR UPDATE", cancellationToken);
        foreach (var seed in StaffMember.CreateDemoStaff(workspaceId))
        {
            var member = await database.Staff.SingleOrDefaultAsync(
                staff => staff.WorkspaceId == workspaceId && staff.Email == seed.Email, cancellationToken);
            if (member is null)
            {
                member = seed;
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

    /// <summary>204 for a visitor of the public demo who has no workspace. That is a normal answer, not an error.</summary>
    private static async Task<Results<Ok<WorkspaceResponse>, NoContent>> GetWorkspaceAsync(
        AccessDbContext database, ICurrentWorkspace current, CancellationToken cancellationToken)
    {
        var workspace = current.Exists
            ? await database.Workspaces
                .Where(candidate => candidate.Id == current.Id)
                .Select(candidate => new WorkspaceResponse(candidate.Name, candidate.ExpiresAt))
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        return workspace is null ? TypedResults.NoContent() : TypedResults.Ok(workspace);
    }

    /// <summary>
    /// The workspaces that nobody can use since this time. The other modules delete their data first, so that a cleanup
    /// that stops halfway finds the workspace again.
    /// </summary>
    public static async Task<List<Guid>> FindExpiredWorkspacesAsync(
        string connectionString, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        return await database.Workspaces.Where(workspace => workspace.ExpiresAt < since)
            .OrderBy(workspace => workspace.ExpiresAt).Select(workspace => workspace.Id).ToListAsync(cancellationToken);
    }

    /// <summary>Its staff and their sessions go with it.</summary>
    public static async Task DeleteWorkspaceAsync(string connectionString, Guid id, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.Workspaces.Where(workspace => workspace.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Deletes the staff sessions that ended before this time.</summary>
    public static async Task DeleteExpiredAsync(
        string connectionString, DateTimeOffset before, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.StaffSessions.Where(session => session.ExpiresAt < before).ExecuteDeleteAsync(cancellationToken);
    }

    private static AccessDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AccessDbContext>();
        AccessDbContext.Configure(options, connectionString);
        return new AccessDbContext(options.Options);
    }
}

/// <param name="ExpiresAt">When the workspace of a visitor and all its data are deleted. Missing without the demo.</param>
public sealed record WorkspaceResponse(string Name, DateTimeOffset? ExpiresAt);

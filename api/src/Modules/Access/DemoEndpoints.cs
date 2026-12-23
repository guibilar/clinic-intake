using System.Diagnostics.Metrics;
using System.Globalization;
using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Access;

/// <summary>What a visitor of the public demo does with their own workspace. Without the demo, these do not exist.</summary>
internal static class DemoEndpoints
{
    /// <summary>A visitor who has a workspace gets the same one again, so a second click creates nothing.</summary>
    public static async Task<Results<Ok<WorkspaceResponse>, Created<WorkspaceResponse>, ProblemHttpResult>> CreateAsync(
        AccessDbContext database,
        IEnumerable<IWorkspaceSeed> seeds,
        DemoOptions demo,
        DemoLimiter limiter,
        CookieSettings cookies,
        TimeProvider time,
        DemoEvents events,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (VisitorWorkspace.Of(http) is { } existing)
        {
            return TypedResults.Ok(View(existing));
        }
        var now = time.GetUtcNow().AsStored();
        if (await database.Workspaces.CountAsync(workspace => workspace.ExpiresAt > now, cancellationToken)
            >= demo.MaxWorkspaces)
        {
            DemoEvents.Refused("demo_full");
            return Problems.Of(StatusCodes.Status503ServiceUnavailable, "demo_full");
        }
        // After the check above, so that a visitor who tries again while the demo is full does not use up their budget.
        if (!limiter.TryCreate(http))
        {
            DemoEvents.Refused("too_many_workspaces");
            http.Response.Headers.RetryAfter =
                DemoLimiter.CreationWindow.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            return Problems.Of(StatusCodes.Status429TooManyRequests, "too_many_workspaces");
        }

        var (token, hash) = SessionCookie.CreateToken();
        var created = new VisitorWorkspace(Guid.CreateVersion7(), Workspace.DefaultName, now + VisitorWorkspace.Lifetime);
        // This row comes first, so that the cleanup finds a workspace that is not complete.
        database.Workspaces.Add(new Workspace
        {
            Id = created.Id,
            Name = created.Name,
            CreatedAt = now,
            ExpiresAt = created.ExpiresAt,
            TokenHash = hash,
        });
        // They have no password, so the only way in is the role switch of this visitor.
        database.Staff.AddRange(StaffMember.CreateDemoStaff(created.Id));
        await database.SaveChangesAsync(cancellationToken);
        http.Features.Set(created);
        try
        {
            foreach (var seed in seeds)
            {
                await seed.SeedAsync(created.Id, cancellationToken);
            }
        }
        catch
        {
            await ExpireAsync(database, created.Id, now, CancellationToken.None);
            throw;
        }
        VisitorWorkspace.Cookie.Send(http.Response, token, created.ExpiresAt, cookies);
        events.Created(created.Id);
        return TypedResults.Created("/api/workspace", View(created));
    }

    /// <summary>The cleanup deletes the data a few minutes later.</summary>
    public static async Task<NoContent> EndAsync(
        AccessDbContext database,
        CookieSettings cookies,
        TimeProvider time,
        DemoEvents events,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (VisitorWorkspace.Of(http) is { } workspace)
        {
            await ExpireAsync(database, workspace.Id, time.GetUtcNow(), cancellationToken);
            events.Ended(workspace.Id);
        }
        VisitorWorkspace.Cookie.Delete(http.Response, cookies);
        return TypedResults.NoContent();
    }

    /// <summary>Signs the visitor in as the admin or the clinician of their own workspace.</summary>
    public static async Task<Results<Ok<StaffView>, ProblemHttpResult>> SwitchRoleAsync(
        SwitchRoleRequest request, StaffSessions sessions, AccessDbContext database, HttpContext http,
        CancellationToken cancellationToken)
    {
        if (VisitorWorkspace.Of(http) is not { } workspace)
        {
            return Problems.Of(StatusCodes.Status401Unauthorized, "no_workspace");
        }
        var member = await database.Staff.AsNoTracking().SingleOrDefaultAsync(
            staff => staff.WorkspaceId == workspace.Id && staff.Role == request.Role, cancellationToken);
        if (member is null)
        {
            return Problems.Of(StatusCodes.Status422UnprocessableEntity, "unknown_role");
        }
        return TypedResults.Ok(await sessions.StartAsync(member, cancellationToken));
    }

    private static WorkspaceResponse View(VisitorWorkspace workspace) => new(workspace.Name, workspace.ExpiresAt);

    private static Task<int> ExpireAsync(
        AccessDbContext database, Guid id, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.Workspaces.Where(workspace => workspace.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(workspace => workspace.ExpiresAt, now), cancellationToken);
}

/// <param name="Role">"admin" or "clinician".</param>
public sealed record SwitchRoleRequest(string Role);

/// <summary>One category for the log entries of the demo.</summary>
internal sealed partial class DemoEvents(ILogger<DemoEvents> logger)
{
    private static readonly Meter Meter = new("ClinicIntake.Demo");
    private static readonly Counter<long> Creations = Meter.CreateCounter<long>("demo.workspaces.created");
    private static readonly Counter<long> Refusals = Meter.CreateCounter<long>("demo.workspaces.refused");

    public static void Refused(string reason) => Refusals.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void Created(Guid workspaceId)
    {
        Creations.Add(1);
        LogCreated(workspaceId);
    }

    [LoggerMessage(EventName = "demo.workspace_ended", Level = LogLevel.Information,
        Message = "A visitor ended workspace {WorkspaceId}")]
    public partial void Ended(Guid workspaceId);

    [LoggerMessage(EventName = "demo.workspace_created", Level = LogLevel.Information,
        Message = "A visitor got workspace {WorkspaceId}")]
    private partial void LogCreated(Guid workspaceId);
}

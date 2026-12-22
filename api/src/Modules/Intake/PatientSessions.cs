using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Intake.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Intake;

/// <summary>Finds the response of a patient. The session cookie selects it, never an ID from the request.</summary>
internal sealed class PatientSessions(
    IntakeDbContext database,
    ICurrentWorkspace workspace,
    IHttpContextAccessor accessor,
    CookieSettings settings,
    TimeProvider time)
{
    private static readonly SessionCookie Cookie = new("clinic-intake-session", SameSiteMode.Lax);

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("There is no request.");

    /// <summary>The response and the end of its session, or null without a valid session.</summary>
    public async Task<(Response Response, DateTimeOffset ExpiresAt)?> FindAsync(CancellationToken cancellationToken)
    {
        if (Cookie.ReadHash(Http.Request) is not { } hash)
        {
            return null;
        }
        var now = time.GetUtcNow();
        var found = await (
            from session in database.Sessions
            join response in database.Responses on session.ResponseId equals response.Id
            where session.TokenHash == hash
                && session.ExpiresAt > now
                && session.WorkspaceId == workspace.Id
                && response.WorkspaceId == workspace.Id
            select new { response, session.ExpiresAt }).SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : (found.response, found.ExpiresAt);
    }

    /// <summary>
    /// Adds a session for a new response, saves both, and sends the cookie. The browser forgets its earlier session, so
    /// that one ends too.
    /// </summary>
    public async Task<DateTimeOffset> StartAsync(Response response, CancellationToken cancellationToken)
    {
        var (token, hash) = SessionCookie.CreateToken();
        var expiresAt = time.GetUtcNow() + PatientSession.Lifetime;
        database.Sessions.Add(new PatientSession
        {
            TokenHash = hash,
            WorkspaceId = response.WorkspaceId,
            ResponseId = response.Id,
            ExpiresAt = expiresAt,
        });
        await database.SaveChangesAsync(cancellationToken);
        if (Cookie.ReadHash(Http.Request) is { } earlier)
        {
            // Two tabs can do this at the same time, and then the second one finds nothing to delete.
            await database.Sessions.Where(session => session.TokenHash == earlier).ExecuteDeleteAsync(cancellationToken);
        }
        Cookie.Send(Http.Response, token, expiresAt, settings);
        return expiresAt;
    }
}

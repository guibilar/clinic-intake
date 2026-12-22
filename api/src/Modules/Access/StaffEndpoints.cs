using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Claims;
using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Access;

/// <summary>One category for the log entries of this module.</summary>
internal sealed partial class AccessEvents(ILogger<AccessEvents> logger)
{
    private static readonly Meter Meter = new("ClinicIntake.Access");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("staff.sign_in.failures");

    /// <summary>Without the address that was typed: it can belong to anybody.</summary>
    public static void SignInFailed(string reason) =>
        Failures.Add(1, new KeyValuePair<string, object?>("reason", reason));

    [LoggerMessage(EventName = "staff.signed_in", Level = LogLevel.Information,
        Message = "Staff {StaffId} signed in to workspace {WorkspaceId}")]
    public partial void SignedIn(Guid workspaceId, Guid staffId);
}

internal static class StaffEndpoints
{
    public static async Task<Results<Ok<StaffView>, ProblemHttpResult>> SignInAsync(
        SignInRequest request,
        AccessDbContext database,
        ICurrentWorkspace workspace,
        PasswordCheck passwords,
        CookieSettings cookies,
        TimeProvider time,
        AccessEvents events,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (!passwords.TryStart(email))
        {
            AccessEvents.SignInFailed("too_many_attempts");
            http.Response.Headers.RetryAfter =
                PasswordCheck.Window.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            return Problems.Of(StatusCodes.Status429TooManyRequests, "too_many_attempts");
        }
        var member = await database.Staff.AsNoTracking().SingleOrDefaultAsync(
            staff => staff.WorkspaceId == workspace.Id && staff.Email == email, cancellationToken);
        if (!PasswordCheck.IsCorrect(member, request.Password))
        {
            AccessEvents.SignInFailed("wrong_credentials");
            return Problems.Of(StatusCodes.Status401Unauthorized, "wrong_credentials");
        }

        var (token, hash) = SessionCookie.CreateToken();
        var now = time.GetUtcNow();
        var expiresAt = now + StaffSession.Lifetime;
        database.StaffSessions.Add(new StaffSession { TokenHash = hash, StaffId = member!.Id, ExpiresAt = expiresAt });
        await database.SaveChangesAsync(cancellationToken);
        var earlier = StaffAuthentication.Cookie.ReadHash(http.Request);
        await database.StaffSessions
            .Where(session => session.TokenHash == earlier || (session.StaffId == member.Id && session.ExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken);

        StaffAuthentication.Cookie.Send(http.Response, token, expiresAt, cookies);
        events.SignedIn(workspace.Id, member.Id);
        return TypedResults.Ok(new StaffView(member.Name, member.Role));
    }

    /// <summary>204 when nobody is signed in: that is a normal answer, not an error.</summary>
    public static Results<Ok<StaffView>, NoContent> GetSession(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.Role) is { } role
            ? TypedResults.Ok(new StaffView(user.FindFirstValue(ClaimTypes.Name)!, role))
            : TypedResults.NoContent();

    public static async Task<NoContent> SignOutAsync(
        AccessDbContext database, CookieSettings cookies, HttpContext http, CancellationToken cancellationToken)
    {
        if (StaffAuthentication.Cookie.ReadHash(http.Request) is { } hash)
        {
            await database.StaffSessions.Where(session => session.TokenHash == hash)
                .ExecuteDeleteAsync(cancellationToken);
        }
        StaffAuthentication.Cookie.Delete(http.Response, cookies);
        return TypedResults.NoContent();
    }
}

public sealed record SignInRequest(string Email, string Password);

/// <param name="Role">"admin" or "clinician".</param>
public sealed record StaffView(string Name, string Role);

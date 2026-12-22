using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Intake.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Intake;

/// <param name="SecureCookie">False only where the system has no HTTPS, such as on a development machine.</param>
internal sealed record IntakeSettings(bool SecureCookie);

/// <summary>Finds the response of a patient. The session cookie selects it, never an ID from the request.</summary>
internal sealed class PatientSessions(
    IntakeDbContext database,
    ICurrentWorkspace workspace,
    IHttpContextAccessor accessor,
    IntakeSettings settings,
    TimeProvider time)
{
    public const string CookieName = "clinic-intake-session";
    private const int TokenBytes = 32;

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("There is no request.");

    /// <summary>The response and the end of its session, or null without a valid session.</summary>
    public async Task<(Response Response, DateTimeOffset ExpiresAt)?> FindAsync(CancellationToken cancellationToken)
    {
        if (CurrentTokenHash() is not { } hash)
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
        var token = RandomNumberGenerator.GetBytes(TokenBytes);
        var expiresAt = time.GetUtcNow() + PatientSession.Lifetime;
        database.Sessions.Add(new PatientSession
        {
            TokenHash = SHA256.HashData(token),
            WorkspaceId = response.WorkspaceId,
            ResponseId = response.Id,
            ExpiresAt = expiresAt,
        });
        await database.SaveChangesAsync(cancellationToken);
        if (CurrentTokenHash() is { } earlier)
        {
            // Two tabs can do this at the same time, and then the second one finds nothing to delete.
            await database.Sessions.Where(session => session.TokenHash == earlier).ExecuteDeleteAsync(cancellationToken);
        }
        Http.Response.Cookies.Append(CookieName, Base64Url.EncodeToString(token), new CookieOptions
        {
            HttpOnly = true,
            Secure = settings.SecureCookie,
            SameSite = SameSiteMode.Lax,
            Path = "/api",
            Expires = expiresAt,
            IsEssential = true,
        });
        return expiresAt;
    }

    private byte[]? CurrentTokenHash()
    {
        Span<byte> token = stackalloc byte[TokenBytes];
        return Http.Request.Cookies[CookieName] is { Length: <= 64 } text
            && Base64Url.DecodeFromChars(text, token, out _, out var length) == OperationStatus.Done
            && length == TokenBytes
                ? SHA256.HashData(token)
                : null;
    }
}

using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicIntake.Modules.Access;

/// <summary>The member of staff who sent the request. Only for endpoints that need a role.</summary>
public interface ICurrentStaff
{
    Guid Id { get; }
    string Name { get; }
}

internal sealed class CurrentStaff(IHttpContextAccessor accessor) : ICurrentStaff
{
    public Guid Id => Guid.Parse(Claim(ClaimTypes.NameIdentifier));
    public string Name => Claim(ClaimTypes.Name);

    private string Claim(string type) =>
        accessor.HttpContext?.User.FindFirstValue(type) ?? throw new InvalidOperationException("Nobody is signed in.");
}

/// <summary>
/// Reads the session of a member of staff from the database for each request. So a sign-out or a removed account works
/// at once, and any API instance can serve the request.
/// </summary>
internal sealed class StaffAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AccessDbContext database,
    ICurrentWorkspace workspace,
    TimeProvider time) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "staff";

    /// <summary>Strict, because no other site has a reason to link into the staff pages.</summary>
    public static readonly SessionCookie Cookie = new("clinic-staff-session", SameSiteMode.Strict);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!workspace.Exists || Cookie.ReadHash(Request) is not { } hash)
        {
            return AuthenticateResult.NoResult();
        }
        var now = time.GetUtcNow();
        var member = await (
            from session in database.StaffSessions
            join staff in database.Staff on session.StaffId equals staff.Id
            where session.TokenHash == hash && session.ExpiresAt > now && staff.WorkspaceId == workspace.Id
            select new { staff.Id, staff.Name, staff.Role }).SingleOrDefaultAsync(Context.RequestAborted);
        if (member is null)
        {
            return AuthenticateResult.NoResult();
        }
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, member.Id.ToString()),
                new Claim(ClaimTypes.Name, member.Name),
                new Claim(ClaimTypes.Role, member.Role),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

/// <summary>Signs a member of staff in, after the caller has checked that they can.</summary>
internal sealed class StaffSessions(
    AccessDbContext database, CookieSettings cookies, TimeProvider time, AccessEvents events, IHttpContextAccessor accessor)
{
    /// <summary>The browser forgets its earlier session, so that one ends too.</summary>
    public async Task<StaffView> StartAsync(StaffMember member, CancellationToken cancellationToken)
    {
        var http = accessor.HttpContext ?? throw new InvalidOperationException("There is no request.");
        var (token, hash) = SessionCookie.CreateToken();
        var now = time.GetUtcNow();
        var expiresAt = now + StaffSession.Lifetime;
        database.StaffSessions.Add(new StaffSession { TokenHash = hash, StaffId = member.Id, ExpiresAt = expiresAt });
        await database.SaveChangesAsync(cancellationToken);
        var earlier = StaffAuthentication.Cookie.ReadHash(http.Request);
        await database.StaffSessions
            .Where(session => session.TokenHash == earlier || (session.StaffId == member.Id && session.ExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken);

        StaffAuthentication.Cookie.Send(http.Response, token, expiresAt, cookies);
        events.SignedIn(member.WorkspaceId, member.Id);
        return new StaffView(member.Name, member.Role);
    }
}

/// <summary>Checks passwords, and limits how many of them somebody can try for one account.</summary>
internal sealed class PasswordCheck : IDisposable
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private const int AttemptsPerWindow = 10;

    private static readonly PasswordHasher<StaffMember> Hasher = new();

    /// <summary>Nobody has this password. A check against it hides from the caller that an account does not exist.</summary>
    private static readonly string UnknownHash = Hash(Guid.NewGuid().ToString());

    private readonly PartitionedRateLimiter<string> _attempts = PartitionedRateLimiter.Create<string, string>(
        email => RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = AttemptsPerWindow,
            Window = Window,
        }));

    public bool TryStart(string email)
    {
        using var lease = _attempts.AttemptAcquire(email);
        return lease.IsAcquired;
    }

    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    public static bool IsCorrect(StaffMember? member, string password) =>
        Hasher.VerifyHashedPassword(null!, member?.PasswordHash ?? UnknownHash, password)
            != PasswordVerificationResult.Failed
        && member is not null;

    public void Dispose() => _attempts.Dispose();
}

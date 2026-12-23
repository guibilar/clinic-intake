using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using ClinicIntake.Modules.Access.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Modules.Access;

/// <summary>The public demo. The defaults fit one small server.</summary>
public sealed record DemoOptions
{
    /// <summary>Each visitor gets a clinic of their own for one day. When this is off, everybody shares the seeded one.</summary>
    public bool Workspaces { get; init; }
    public int MaxWorkspaces { get; init; } = 100;
    public int WorkspacesPerClientPerHour { get; init; } = 10;

    /// <summary>One address can be a school or an office, so its budget is larger than that of one workspace.</summary>
    public int RequestsPerClientPerSecond { get; init; } = 20;
    public int RequestsPerWorkspacePerSecond { get; init; } = 5;

    /// <summary>How many seconds of the budget somebody can use at once.</summary>
    public int BurstSeconds { get; init; } = 40;

    /// <summary>With the unfinished ones.</summary>
    public int MaxResponses { get; init; } = 50;

    /// <summary>Forms and shared sections together, with the seeded ones.</summary>
    public int MaxDefinitions { get; init; } = 20;

    /// <summary>The versions of all forms and shared sections together, with the seeded ones.</summary>
    public int MaxVersions { get; init; } = 60;
}

/// <summary>How much one workspace can hold. Without the public demo, there is no limit.</summary>
public sealed record WorkspaceLimits(int Responses, int Definitions, int Versions)
{
    internal static WorkspaceLimits Of(DemoOptions demo) => demo.Workspaces
        ? new(demo.MaxResponses, demo.MaxDefinitions, demo.MaxVersions)
        : new(int.MaxValue, int.MaxValue, int.MaxValue);
}

/// <summary>
/// What a module puts into the new workspace of a visitor. The new workspace is already the current one. The modules
/// run in the order of their registration.
/// </summary>
public interface IWorkspaceSeed
{
    Task SeedAsync(Guid workspaceId, CancellationToken cancellationToken);
}

/// <summary>Marks an endpoint that also works for a visitor who has no workspace yet.</summary>
public sealed class WorkspaceOptional
{
    public static readonly WorkspaceOptional Instance = new();
}

/// <summary>The workspace that belongs to the cookie of the request.</summary>
internal sealed record VisitorWorkspace(Guid Id, string Name, DateTimeOffset ExpiresAt)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    public static readonly SessionCookie Cookie = new("clinic-demo", SameSiteMode.Lax);

    public static VisitorWorkspace? Of(HttpContext? context) => context?.Features.Get<VisitorWorkspace>();
}

internal sealed class VisitorsWorkspace(IHttpContextAccessor accessor) : ICurrentWorkspace
{
    public bool Exists => VisitorWorkspace.Of(accessor.HttpContext) is not null;

    public Guid Id => VisitorWorkspace.Of(accessor.HttpContext)?.Id
        ?? throw new InvalidOperationException("The request has no workspace.");
}

/// <summary>
/// Keeps one visitor from using up the demo of all others. The counts are in the memory of one API instance, and nothing
/// stores the address of a visitor.
/// </summary>
internal sealed class DemoLimiter(DemoOptions demo) : IDisposable
{
    public static readonly TimeSpan CreationWindow = TimeSpan.FromHours(1);

    private readonly PartitionedRateLimiter<string> _creations = PartitionedRateLimiter.Create<string, string>(
        client => RateLimitPartition.GetFixedWindowLimiter(client, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = demo.WorkspacesPerClientPerHour,
            Window = CreationWindow,
        }));

    private readonly PartitionedRateLimiter<string> _clients =
        Create<string>(demo.RequestsPerClientPerSecond, demo.BurstSeconds);
    private readonly PartitionedRateLimiter<Guid> _workspaces =
        Create<Guid>(demo.RequestsPerWorkspacePerSecond, demo.BurstSeconds);

    public bool TryCreate(HttpContext context) => IsAllowed(_creations, ClientOf(context));
    public bool TryRequest(HttpContext context) => IsAllowed(_clients, ClientOf(context));
    public bool TryRequest(VisitorWorkspace workspace) => IsAllowed(_workspaces, workspace.Id);

    public void Dispose()
    {
        _creations.Dispose();
        _clients.Dispose();
        _workspaces.Dispose();
    }

    private static PartitionedRateLimiter<T> Create<T>(int perSecond, int burstSeconds)
        where T : notnull =>
        PartitionedRateLimiter.Create<T, T>(key => RateLimitPartition.GetTokenBucketLimiter(
            key, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = perSecond * burstSeconds,
                TokensPerPeriod = perSecond,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            }));

    private static bool IsAllowed<T>(PartitionedRateLimiter<T> limiter, T key)
    {
        using var lease = limiter.AttemptAcquire(key);
        return lease.IsAcquired;
    }

    /// <summary>The address of the client. A customer with IPv6 has at least a /64 network, so that counts as one.</summary>
    internal static string ClientOf(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress ?? IPAddress.None;
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }
}

internal static class VisitorWorkspaces
{
    /// <summary>
    /// Finds the workspace of each API request before anything else reads its data. Without one, only the endpoints
    /// with <see cref="WorkspaceOptional"/> run.
    /// </summary>
    public static async Task ResolveAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Path.StartsWithSegments("/api") || context.GetEndpoint() is not { } endpoint)
        {
            await next(context);
            return;
        }
        var limiter = context.RequestServices.GetRequiredService<DemoLimiter>();
        if (!limiter.TryRequest(context))
        {
            await TooManyRequests(context);
            return;
        }
        var workspace = await FindAsync(context);
        if (workspace is not null && !limiter.TryRequest(workspace))
        {
            await TooManyRequests(context);
            return;
        }
        if (workspace is null && endpoint.Metadata.GetMetadata<WorkspaceOptional>() is null)
        {
            await Problems.Of(StatusCodes.Status401Unauthorized, "no_workspace").ExecuteAsync(context);
            return;
        }
        context.Features.Set(workspace);
        await next(context);
    }

    private static async Task<VisitorWorkspace?> FindAsync(HttpContext context)
    {
        if (VisitorWorkspace.Cookie.ReadHash(context.Request) is not { } hash)
        {
            return null;
        }
        var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        return await context.RequestServices.GetRequiredService<AccessDbContext>().Workspaces
            .Where(workspace => workspace.TokenHash == hash && workspace.ExpiresAt > now)
            .Select(workspace => new VisitorWorkspace(workspace.Id, workspace.Name, workspace.ExpiresAt!.Value))
            .SingleOrDefaultAsync(context.RequestAborted);
    }

    private static Task TooManyRequests(HttpContext context)
    {
        context.Response.Headers.RetryAfter = 2.ToString(CultureInfo.InvariantCulture);
        return Problems.Of(StatusCodes.Status429TooManyRequests, "too_many_requests").ExecuteAsync(context);
    }
}

using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicIntake.Modules.Audit;

/// <summary>The audit log. The application can add and read entries, but its database role cannot change them.</summary>
public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        return services
            .AddDbContext<AuditDbContext>(options => AuditDbContext.Configure(options, connectionString))
            .AddSingleton<IAuditLog, AuditLog>();
    }

    public static IEndpointRouteBuilder MapAuditModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/admin/audit", ListAsync)
            .WithName("listAuditEntries")
            .RequireAuthorization(StaffRoles.Admin);
        return endpoints;
    }

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.MigrateAloneAsync(cancellationToken);
    }

    /// <summary>The entries of a workspace end with it. Nothing else can delete one.</summary>
    public static async Task DeleteWorkspaceAsync(string connectionString, Guid id, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.Entries.Where(entry => entry.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
    }

    private static AuditDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AuditDbContext>();
        AuditDbContext.Configure(options, connectionString);
        return new AuditDbContext(options.Options);
    }

    private static async Task<Ok<Page<AuditEntryView>>> ListAsync(
        PageCursor? cursor,
        int? limit,
        AuditDbContext database,
        ICurrentWorkspace workspace,
        CancellationToken cancellationToken)
    {
        var size = PageCursor.SizeOf(limit);
        var entries = database.Entries.Where(entry => entry.WorkspaceId == workspace.Id);
        if (cursor is { } last)
        {
            entries = entries.Where(entry => EF.Functions.LessThan(
                ValueTuple.Create(entry.OccurredAt, entry.Id), ValueTuple.Create(last.Time, last.Id)));
        }
        var rows = await entries
            .OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.Id)
            .Take(size + 1)
            .Select(entry => new AuditEntryView(
                entry.Id, entry.OccurredAt, entry.Action, entry.StaffName, entry.TargetId, entry.Slug, entry.Version,
                entry.TraceId))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(PageCursor.PageOf(rows, size, entry => new PageCursor(entry.OccurredAt, entry.Id)));
    }
}

/// <param name="Action">Such as "response.read" or "form.published".</param>
/// <param name="StaffName">Missing when a patient did it.</param>
/// <param name="TargetId">The response, form, or shared section.</param>
/// <param name="Slug">The name in addresses of the form or section.</param>
/// <param name="Version">Of the form or section.</param>
/// <param name="TraceId">Finds the logs of the request.</param>
public sealed record AuditEntryView(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string? StaffName,
    Guid TargetId,
    string Slug,
    int Version,
    string? TraceId);

using System.Diagnostics;
using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Audit;

/// <summary>What the audit log records. The names are part of the API.</summary>
public static class AuditActions
{
    public const string ResponseSubmitted = "response.submitted";
    public const string ResponseRead = "response.read";
    public const string ResponseExported = "response.exported";
    public const string ResponseReviewed = "response.reviewed";
    public const string FormPublished = "form.published";
    public const string FormRolledBack = "form.rolled_back";

    /// <summary>A newer version than the active one, for example to undo a rollback.</summary>
    public const string FormActivated = "form.activated";
    public const string SectionPublished = "section.published";

    /// <summary>An admin started the delivery to the health record again. The target is the response.</summary>
    public const string DeliveryRetried = "delivery.retried";
}

/// <param name="Action">One of <see cref="AuditActions"/>.</param>
/// <param name="TargetId">The response, form, or shared section.</param>
/// <param name="Slug">Of the form or section.</param>
/// <param name="Version">Of the form or section.</param>
public sealed record AuditEvent(string Action, Guid TargetId, string Slug, int Version);

public interface IAuditLog
{
    /// <summary>
    /// Adds an entry in the open transaction of another module. So the change and its entry exist together, or neither
    /// of them does.
    /// </summary>
    /// <param name="database">The database context that holds the transaction.</param>
    /// <param name="staff">Null when a patient did it. A patient can have the cookie of staff too.</param>
    /// <param name="entry">What happened.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    Task AddAsync(DbContext database, ICurrentStaff? staff, AuditEvent entry, CancellationToken cancellationToken);
}

internal sealed class AuditLog(ICurrentWorkspace workspace, TimeProvider time) : IAuditLog
{
    public Task AddAsync(
        DbContext database, ICurrentStaff? staff, AuditEvent entry, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An audit entry needs the transaction of its change.");
        }
        // SQL instead of AuditDbContext, because that one has its own connection and so its own transaction.
        return database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO audit.audit_entry
                (id, workspace_id, occurred_at, action, staff_id, staff_name, target_id, slug, version, trace_id)
            VALUES ({Guid.CreateVersion7()}, {workspace.Id}, {time.GetUtcNow()}, {entry.Action}, {staff?.Id},
                {staff?.Name}, {entry.TargetId}, {entry.Slug}, {entry.Version},
                {Activity.Current?.TraceId.ToHexString()})
            """,
            cancellationToken);
    }
}

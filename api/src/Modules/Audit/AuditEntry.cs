namespace ClinicIntake.Modules.Audit;

/// <summary>Who did what, and when. An entry never changes, and it never holds an answer.</summary>
internal sealed class AuditEntry
{
    public const int MaxNameLength = 100;
    public const int MaxActionLength = 40;
    public const int TraceIdLength = 32;

    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required DateTimeOffset OccurredAt { get; init; }
    public required string Action { get; init; }

    /// <summary>Null for a patient, who has no account.</summary>
    public Guid? StaffId { get; init; }

    /// <summary>A copy, so that the entry stays readable after an account changes.</summary>
    public string? StaffName { get; init; }

    /// <summary>The response, form, or shared section.</summary>
    public required Guid TargetId { get; init; }

    /// <summary>The name in addresses of the form or section.</summary>
    public required string Slug { get; init; }
    public required int Version { get; init; }

    /// <summary>Finds the logs of the request.</summary>
    public string? TraceId { get; init; }
}

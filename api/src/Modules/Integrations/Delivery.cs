namespace ClinicIntake.Modules.Integrations;

/// <summary>The states of a delivery. They are part of the API.</summary>
internal static class DeliveryStatus
{
    public const string Pending = "pending";
    public const string Sending = "sending";
    public const string Delivered = "delivered";
    public const string NeedsAttention = "needs-attention";
    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Pending, Sending, Delivered, NeedsAttention };
}

/// <summary>One submitted response on its way to the health record system. It holds no answer.</summary>
internal sealed class Delivery
{
    public const int MaxStatusLength = 20;
    public const int MaxErrorCodeLength = 40;
    public const int MaxExternalIdLength = 64;
    public const int MaxSlugLength = 100;
    public const int TraceParentLength = 55;

    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required Guid ResponseId { get; init; }

    /// <summary>Of the form, for the list of an admin.</summary>
    public required string Slug { get; init; }
    public required int Version { get; init; }
    public required string Status { get; set; }

    /// <summary>Started attempts since the submission or the last retry by an admin.</summary>
    public required int Attempts { get; set; }

    /// <summary>
    /// When a worker can take it. During an attempt, this is the end of the lease: if the worker stops, another one
    /// takes it then.
    /// </summary>
    public required DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>Another one for each attempt. A worker whose lease ended can no longer write its result.</summary>
    public Guid? LeaseId { get; set; }
    public string? LastErrorCode { get; set; }

    /// <summary>The ID in the health record system.</summary>
    public string? ExternalId { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>The trace of the submission, so that a later attempt links back to it.</summary>
    public string? TraceParent { get; init; }
}

/// <summary>An answer of the medication search that all instances share. It has no link to a patient.</summary>
internal sealed class CachedLookup
{
    public const int MaxSourceLength = 40;

    public required string Source { get; init; }
    public required string Query { get; init; }
    public required string Results { get; set; }
    public required DateTimeOffset ExpiresAt { get; set; }
}

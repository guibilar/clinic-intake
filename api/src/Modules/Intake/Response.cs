using ClinicIntake.FormEngine;

namespace ClinicIntake.Modules.Intake;

/// <summary>One patient's answers to one form version. It keeps that version until the end.</summary>
internal sealed class Response
{
    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required Guid FormVersionId { get; init; }

    /// <summary>The answers as JSON: a list of FHIR QuestionnaireResponse items.</summary>
    public required string Answers { get; set; }

    /// <summary>Increases with each change. A save with another revision is refused.</summary>
    public required int Revision { get; set; }
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Null for a draft. After this is set, only the review changes.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }

    /// <summary>When a clinician marked the response as reviewed.</summary>
    public DateTimeOffset? ReviewedAt { get; init; }

    /// <summary>The name of the clinician.</summary>
    public string? ReviewedBy { get; init; }
    public List<ResponseFlag> Flags { get; } = [];

    public void Submit(IEnumerable<Flag> flags, DateTimeOffset now)
    {
        // PostgreSQL keeps microseconds. A repeated submission must show the same time.
        SubmittedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        Revision++;
        Flags.AddRange(flags.Select((flag, position) => new ResponseFlag
        {
            ResponseId = Id,
            Position = position,
            LinkId = flag.LinkId,
            Severity = flag.Severity,
            Message = flag.Message,
        }));
    }
}

/// <summary>A copy of the flag at submission, so that it does not depend on the engine of the future.</summary>
internal sealed class ResponseFlag
{
    public const int MaxLinkIdLength = 64;
    public const int MaxSeverityLength = 16;

    /// <summary>The severity that a clinician must see first. The other one is "info".</summary>
    public const string Important = "important";

    public required Guid ResponseId { get; init; }
    public required int Position { get; init; }
    public required string LinkId { get; init; }
    public required string Severity { get; init; }
    public required string Message { get; init; }
}

/// <summary>Gives one browser access to one response. Only a hash of its token is stored.</summary>
internal sealed class PatientSession
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public required byte[] TokenHash { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required Guid ResponseId { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
}

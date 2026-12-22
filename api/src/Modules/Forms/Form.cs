namespace ClinicIntake.Modules.Forms;

/// <summary>A form keeps its identity and slug. Its content is in its versions.</summary>
internal sealed class Form
{
    public const int MaxSlugLength = 64;

    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required string Slug { get; init; }

    /// <summary>What a new response uses. A response that exists keeps its own version.</summary>
    public Guid? ActiveVersionId { get; set; }
}

/// <summary>A published version. It never changes, and the application role has no right to change it.</summary>
internal sealed class FormVersion
{
    public required Guid Id { get; init; }
    public required Guid FormId { get; init; }
    public required int Number { get; init; }

    /// <summary>The complete definition as JSON, flag rules included.</summary>
    public required string Definition { get; init; }
    public required byte[] ContentHash { get; init; }
    public required DateTimeOffset PublishedAt { get; init; }
}

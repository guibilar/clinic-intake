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

    /// <summary>The items as JSON before the shared sections were inserted. A bulk publish starts from here.</summary>
    public required string SourceItem { get; set; }
    public required DateTimeOffset PublishedAt { get; init; }

    /// <summary>The name of the admin. Null for a seeded version.</summary>
    public string? PublishedBy { get; init; }
}

/// <summary>Questions that several forms share.</summary>
internal sealed class Section
{
    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required string Slug { get; init; }
}

/// <summary>A published version of a section. It never changes, and a form uses exactly one version.</summary>
internal sealed class SectionVersion
{
    public required Guid Id { get; init; }
    public required Guid SectionId { get; init; }
    public required int Number { get; init; }
    public required string Title { get; init; }

    /// <summary>The questions as JSON, flag rules included.</summary>
    public required string Item { get; init; }
    public required DateTimeOffset PublishedAt { get; init; }
    public string? PublishedBy { get; init; }
}

/// <summary>Says that a form version contains a section version.</summary>
internal sealed class FormVersionSection
{
    public required Guid FormVersionId { get; init; }
    public required Guid SectionVersionId { get; init; }
}

/// <summary>What an admin edits. No patient ever sees it, so it can be incomplete.</summary>
internal abstract class Draft
{
    public const int MaxTitleLength = 1000;

    /// <summary>The form or the section.</summary>
    public required Guid OwnerId { get; init; }
    public required Guid WorkspaceId { get; init; }
    public required string Title { get; set; }

    /// <summary>The items as JSON.</summary>
    public required string Item { get; set; }

    /// <summary>Increases with each change. A change that names an older one is rejected.</summary>
    public int Revision { get; set; } = 1;
}

internal sealed class FormDraft : Draft;

internal sealed class SectionDraft : Draft;

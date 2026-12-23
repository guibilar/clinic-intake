namespace ClinicIntake.Modules.Access;

/// <summary>One clinic. All data belongs to one workspace and is never visible from another.</summary>
internal sealed class Workspace
{
    public const int MaxNameLength = 100;
    public const string DefaultName = "Harbor Clinic";

    public static readonly Guid SeededId = new("0193e2a0-0000-7000-8000-000000000001");

    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>After this time, nobody has access and the cleanup deletes all data. Null for the seeded workspace.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>The hash of the token in the cookie of the visitor. Null for the seeded workspace.</summary>
    public byte[]? TokenHash { get; init; }
}

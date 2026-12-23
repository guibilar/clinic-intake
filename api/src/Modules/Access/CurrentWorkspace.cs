namespace ClinicIntake.Modules.Access;

/// <summary>The workspace that a request belongs to. Every query for workspace data filters by it.</summary>
public interface ICurrentWorkspace
{
    Guid Id { get; }

    /// <summary>False for a visitor of the public demo who has no workspace yet.</summary>
    bool Exists => true;
}

/// <summary>Without the public demo, everybody shares the seeded workspace.</summary>
internal sealed class SeededWorkspace : ICurrentWorkspace
{
    public Guid Id => Workspace.SeededId;
}

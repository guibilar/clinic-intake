namespace ClinicIntake.Modules.Access;

/// <summary>The workspace that a request belongs to. Every query for workspace data filters by it.</summary>
public interface ICurrentWorkspace
{
    Guid Id { get; }
}

/// <summary>Until visitors get their own workspace (phase 9), there is only the seeded one.</summary>
internal sealed class SeededWorkspace : ICurrentWorkspace
{
    public Guid Id => Workspace.SeededId;
}

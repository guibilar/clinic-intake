namespace ClinicIntake.Modules.Access;

/// <summary>The two roles of staff. Each one is also the name of its authorization policy.</summary>
public static class StaffRoles
{
    public const string Admin = "admin";
    public const string Clinician = "clinician";
}

/// <summary>A person who works at the clinic.</summary>
internal sealed class StaffMember
{
    public const int MaxNameLength = 100;
    public const int MaxEmailLength = 254;

    public required Guid Id { get; init; }
    public required Guid WorkspaceId { get; init; }

    /// <summary>In lower case.</summary>
    public required string Email { get; init; }
    public required string Name { get; init; }
    public required string Role { get; init; }

    /// <summary>Empty when nobody can sign in with a password.</summary>
    public string PasswordHash { get; set; } = "";

    /// <summary>One admin and one clinician, without passwords.</summary>
    public static StaffMember[] CreateDemoStaff(Guid workspaceId) =>
    [
        Create(workspaceId, "Demo admin", StaffRoles.Admin),
        Create(workspaceId, "Demo clinician", StaffRoles.Clinician),
    ];

    private static StaffMember Create(Guid workspaceId, string name, string role) => new()
    {
        Id = Guid.CreateVersion7(),
        WorkspaceId = workspaceId,
        Email = $"{role}@example.org",
        Name = name,
        Role = role,
    };
}

/// <summary>One browser in which a member of staff is signed in.</summary>
internal sealed class StaffSession
{
    /// <summary>One working day.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(10);

    /// <summary>The database never holds the token itself, so a copy of the database opens no session.</summary>
    public required byte[] TokenHash { get; init; }
    public required Guid StaffId { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
}

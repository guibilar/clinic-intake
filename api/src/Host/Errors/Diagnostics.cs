using ClinicIntake.Modules.Access;

namespace ClinicIntake.Host.Errors;

internal static class Diagnostics
{
    /// <summary>Appears in the exception only. Tests check that it never reaches a response or telemetry.</summary>
    public const string SecretDetail = "marker-7f3a-must-not-leak";

    /// <summary>A deliberate failure, to prove that an error ID finds its log and trace. Off by default.</summary>
    public static void MapDiagnostics(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/diagnostics/error", IResult () => throw new InvalidOperationException(SecretDetail))
            .WithMetadata(WorkspaceOptional.Instance);
}

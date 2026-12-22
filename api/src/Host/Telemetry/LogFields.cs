namespace ClinicIntake.Host.Telemetry;

/// <summary>
/// The only structured fields that may leave the process. A value that is not listed here is dropped, so a new log
/// call cannot leak an answer by accident. Add a field only when it can never hold patient input.
/// </summary>
internal static class LogFields
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "attempt",
        "clientTraceId",
        "clientVersion",
        "componentType",
        "envName",
        "errorCode",
        "formId",
        "formVersion",
        "outcome",
        "responseId",
        "route",
        "sectionId",
        "sectionVersion",
        "staffId",
        "workspaceId",
    };

    public static bool IsAllowed(string name) => Allowed.Contains(name);
}

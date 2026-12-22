using ClinicIntake.Modules.Integrations.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicIntake.Modules.Integrations;

/// <summary>The names of the external services. They are part of the API and of the metrics.</summary>
internal static class ServiceNames
{
    public const string MedicationSearch = "medication-search";
    public const string HealthRecord = "health-record";
    public static readonly IReadOnlyList<string> All = [MedicationSearch, HealthRecord];
}

internal static class SimulatorModes
{
    public const string Normal = "normal";
    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Normal, "slow", "failing", "rejecting" };
}

/// <summary>The failure mode that an admin chose for one service. A row exists only after a choice.</summary>
internal sealed class SimulatorMode
{
    public required Guid WorkspaceId { get; init; }
    public required string Service { get; init; }
    public required string Mode { get; set; }
}

/// <param name="Url">Where the service is for this call.</param>
/// <param name="WorkspaceId">Null for a real service, which must not get it.</param>
/// <param name="Mode">One of <see cref="SimulatorModes"/>.</param>
internal sealed record ServiceTarget(Uri Url, Guid? WorkspaceId, string Mode)
{
    /// <summary>Somebody caused the failures, so they must not alert anybody.</summary>
    public bool IsDisturbed => Mode != SimulatorModes.Normal;
}

/// <summary>Finds where a call goes: to the configured service, or to the simulator while it plays a failure.</summary>
internal sealed class ServiceTargets(IOptions<IntegrationsOptions> options, IntegrationsDbContext database)
{
    /// <summary>Null when the service is not configured.</summary>
    public async Task<ServiceTarget?> FindAsync(string service, Guid workspaceId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var url = service == ServiceNames.HealthRecord ? settings.HealthRecordUrl : settings.MedicationSearchUrl;
        if (url is null || settings.SimulatorUrl is not { } simulator)
        {
            return url is null ? null : new ServiceTarget(url, null, SimulatorModes.Normal);
        }
        var mode = await database.SimulatorModes.AsNoTracking()
            .Where(row => row.WorkspaceId == workspaceId && row.Service == service)
            .Select(row => row.Mode)
            .SingleOrDefaultAsync(cancellationToken) ?? SimulatorModes.Normal;
        if (mode != SimulatorModes.Normal)
        {
            // The real service cannot play a failure.
            url = new Uri(simulator, service == ServiceNames.HealthRecord ? "fhir/" : "REST/");
        }
        var isSimulator = Uri.Compare(url, simulator, UriComponents.SchemeAndServer, UriFormat.Unescaped,
            StringComparison.OrdinalIgnoreCase) == 0;
        return new ServiceTarget(url, isSimulator ? workspaceId : null, mode);
    }
}

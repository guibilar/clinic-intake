namespace ClinicIntake.Modules.Integrations;

/// <summary>The section "Integrations" of the configuration. Each address ends with a slash.</summary>
public sealed class IntegrationsOptions
{
    /// <summary>The RxNorm API or the simulator. Without it, patients type each medication as text.</summary>
    public Uri? MedicationSearchUrl { get; set; }

    /// <summary>A FHIR R4 server. Without it, deliveries wait.</summary>
    public Uri? HealthRecordUrl { get; set; }

    /// <summary>With it, an admin can make a service slow, failing, or rejecting. Never set it in production.</summary>
    public Uri? SimulatorUrl { get; set; }

    /// <summary>
    /// For this instance. The provider allows 20 requests each second for one address, and all instances together must
    /// stay below 15.
    /// </summary>
    public int MedicationSearchesPerSecond { get; set; } = 7;

    /// <summary>Off for an instance that only answers requests.</summary>
    public bool SendsDeliveries { get; set; } = true;
}

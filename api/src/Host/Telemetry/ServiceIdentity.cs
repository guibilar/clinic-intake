using System.Reflection;

namespace ClinicIntake.Host.Telemetry;

internal sealed record ServiceIdentity(string Name, string Version, string Environment)
{
    public const string Api = "clinic-intake-api";
    /// <summary>Not the name of the API: an alert watches if that one still sends metrics.</summary>
    public const string Cleanup = "clinic-intake-cleanup";
    public const string Migrate = "clinic-intake-migrate";

    public static ServiceIdentity For(string name, IHostEnvironment environment) => new(
        name,
        typeof(ServiceIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown",
        environment.EnvironmentName);
}

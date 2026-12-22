using System.Reflection;

namespace ClinicIntake.Host.Telemetry;

internal sealed record ServiceIdentity(string Name, string Version, string Environment)
{
    public static ServiceIdentity For(IHostEnvironment environment) => new(
        "clinic-intake-api",
        typeof(ServiceIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown",
        environment.EnvironmentName);
}

namespace ClinicIntake.Host;

internal static class ConfigurationExtensions
{
    public static string RequireConnectionString(this IConfiguration configuration, string name) =>
        configuration.GetConnectionString(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"The setting ConnectionStrings:{name} is missing.");
}

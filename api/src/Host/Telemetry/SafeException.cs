namespace ClinicIntake.Host.Telemetry;

internal static class SafeException
{
    /// <summary>The types of the exception and its causes, for example <c>DbUpdateException > PostgresException</c>.</summary>
    public static string Types(Exception exception)
    {
        var types = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            types.Add(current.GetType().FullName ?? current.GetType().Name);
        }
        return string.Join(" > ", types);
    }
}

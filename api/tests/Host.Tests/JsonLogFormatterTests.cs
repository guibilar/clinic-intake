using System.Text.Json;
using ClinicIntake.Host.Telemetry;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClinicIntake.Host.Tests;

public sealed class JsonLogFormatterTests
{
    private const string Marker = "marker-typed-by-a-patient";

    [Fact]
    public void Writes_allowed_fields_and_drops_the_rest()
    {
        List<KeyValuePair<string, object?>> state =
        [
            new("FormId", "cardiology"),
            new("Answer", Marker),
            new("{OriginalFormat}", "Saved {Answer} for {FormId}"),
        ];
        var line = Format(state, new InvalidOperationException(Marker, new TimeoutException(Marker)));
        var entry = JsonDocument.Parse(line).RootElement;

        Assert.DoesNotContain(Marker, line);
        Assert.Equal("response.saved", entry.GetProperty("event").GetString());
        Assert.Equal("cardiology", entry.GetProperty("formId").GetString());
        Assert.Equal("Saved {Answer} for {FormId}", entry.GetProperty("message").GetString());
        Assert.Equal("System.InvalidOperationException > System.TimeoutException",
            entry.GetProperty("exceptionType").GetString());
    }

    private static string Format(List<KeyValuePair<string, object?>> state, Exception exception)
    {
        var formatter = new JsonLogFormatter(new ServiceIdentity("api", "1.0", "Testing"), TimeProvider.System);
        var entry = new LogEntry<List<KeyValuePair<string, object?>>>(
            LogLevel.Information, "Category", new EventId(1, "response.saved"), state, exception, (_, _) => Marker);
        using var output = new StringWriter();
        formatter.Write(in entry, scopeProvider: null, output);
        return output.ToString();
    }
}

using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace ClinicIntake.Host.Telemetry;

/// <summary>
/// One flat JSON object for each entry. It writes the message template and the allowed fields, never the rendered
/// message, and the type and stack trace of an exception, never its message. Both can contain patient input.
/// </summary>
internal sealed class JsonLogFormatter(ServiceIdentity service, TimeProvider time) : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "clinic-json";

    public override void Write<TState>(
        in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("timestamp", time.GetUtcNow());
            json.WriteString("level", logEntry.LogLevel.ToString());
            json.WriteString("event", logEntry.EventId.Name ?? logEntry.Category);
            json.WriteString("service", service.Name);
            json.WriteString("version", service.Version);
            json.WriteString("environment", service.Environment);
            json.WriteString("category", logEntry.Category);
            if (Activity.Current is { } activity)
            {
                json.WriteString("traceId", activity.TraceId.ToHexString());
                json.WriteString("spanId", activity.SpanId.ToHexString());
            }
            WriteState(json, logEntry.State);
            WriteException(json, logEntry.Exception);
            json.WriteEndObject();
        }
        textWriter.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private static void WriteState<TState>(Utf8JsonWriter json, TState state)
    {
        if (state is not IEnumerable<KeyValuePair<string, object?>> fields)
        {
            return;
        }
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in fields)
        {
            if (name == "{OriginalFormat}")
            {
                json.WriteString("message", value?.ToString());
            }
            else if (LogFields.IsAllowed(name) && written.Add(name))
            {
                json.WriteString(JsonNamingPolicy.CamelCase.ConvertName(name), value?.ToString());
            }
        }
    }

    private static void WriteException(Utf8JsonWriter json, Exception? exception)
    {
        if (exception is null)
        {
            return;
        }
        json.WriteString("exceptionType", SafeException.Types(exception));
        json.WriteString("stackTrace", exception.StackTrace);
    }
}

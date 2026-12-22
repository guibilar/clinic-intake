using OpenTelemetry;
using OpenTelemetry.Logs;

namespace ClinicIntake.Host.Telemetry;

/// <summary>Applies the rules of <see cref="JsonLogFormatter"/> to exported logs. It must run before the exporter.</summary>
internal sealed class SafeLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var fields = (data.Attributes ?? [])
            .Where(field => field.Key == "{OriginalFormat}" || LogFields.IsAllowed(field.Key))
            .ToList();
        if (data.EventId.Name is { } eventName)
        {
            fields.Add(new("event", eventName));
        }
        if (data.Exception is { } exception)
        {
            fields.Add(new("exception.type", SafeException.Types(exception)));
            fields.Add(new("exception.stacktrace", exception.StackTrace));
            data.Exception = null;
        }
        data.Attributes = fields;
        data.FormattedMessage = null;
    }
}

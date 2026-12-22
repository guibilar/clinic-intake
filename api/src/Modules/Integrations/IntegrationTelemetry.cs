using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Integrations;

/// <summary>One category for the log entries of this module.</summary>
internal sealed class IntegrationEvents;

/// <summary>
/// Service names, fixed codes, counts, and durations only. The label "simulated" marks failures that an admin of the
/// demo caused, so that no alert counts them.
/// </summary>
internal static class IntegrationTelemetry
{
    /// <summary>
    /// The automatic tracing of the HTTP client is off, because its address has the search text of a patient.
    /// </summary>
    public static readonly ActivitySource Source = new("ClinicIntake.Integrations");

    private static readonly Meter Meter = new("ClinicIntake.Integrations");
    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("integration.requests");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram(
        "integration.duration", unit: "s", advice: new InstrumentAdvice<double>
        {
            HistogramBucketBoundaries = [0.025, 0.05, 0.1, 0.25, 0.5, 1, 1.5, 2.5, 5, 10],
        });
    private static readonly Counter<long> Fallbacks = Meter.CreateCounter<long>("lookup.fallbacks");
    private static readonly Counter<long> Lookups = Meter.CreateCounter<long>("lookup.requests");
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>("delivery.attempts");
    private static readonly ConcurrentDictionary<(string Service, object Circuit), bool> OpenCircuits = new();
    private static (int Pending, int NeedsAttention, double OldestSeconds)? _backlog;

    static IntegrationTelemetry()
    {
        Meter.CreateObservableGauge("integration.circuit.state", () => ServiceNames.All.Select(service =>
            new Measurement<int>(OpenCircuits.Keys.Any(key => key.Service == service) ? 1 : 0,
                new KeyValuePair<string, object?>("service", service))),
            description: "1 while a circuit is open");
        Meter.CreateObservableGauge("delivery.pending", () => Read(backlog => backlog.Pending));
        Meter.CreateObservableGauge("delivery.needs_attention", () => Read(backlog => backlog.NeedsAttention));
        Meter.CreateObservableGauge("delivery.oldest_age", () => Read(backlog => backlog.OldestSeconds), unit: "s");

        static IEnumerable<Measurement<T>> Read<T>(Func<(int Pending, int NeedsAttention, double OldestSeconds), T> value)
            where T : struct => _backlog is { } backlog ? [new Measurement<T>(value(backlog))] : [];
    }

    public static void Called(string service, string outcome, bool isSimulated, TimeSpan duration)
    {
        var tags = new TagList { { "service", service }, { "outcome", outcome }, { "simulated", isSimulated } };
        Requests.Add(1, tags);
        Duration.Record(duration.TotalSeconds, tags);
    }

    public static void CircuitOpened(string service, object circuit) => OpenCircuits[(service, circuit)] = true;

    public static void CircuitClosed(string service, object circuit) => OpenCircuits.TryRemove((service, circuit), out _);

    /// <param name="fallbackReason">Null when the patient got results.</param>
    /// <param name="isSimulated">An admin of the demo caused it.</param>
    public static void LookedUp(string? fallbackReason, bool isSimulated)
    {
        Lookups.Add(1, new KeyValuePair<string, object?>("simulated", isSimulated));
        if (fallbackReason is not null)
        {
            Fallbacks.Add(1, new TagList { { "reason", fallbackReason }, { "simulated", isSimulated } });
        }
    }

    public static void Attempted(string outcome, bool isSimulated) =>
        Attempts.Add(1, new TagList { { "outcome", outcome }, { "simulated", isSimulated } });

    /// <summary>All instances read the same table, so a dashboard takes the maximum and not the sum.</summary>
    public static void SetBacklog(int pending, int needsAttention, TimeSpan oldest) =>
        _backlog = (pending, needsAttention, oldest.TotalSeconds);
}

internal static partial class IntegrationLog
{
    [LoggerMessage(
        EventName = "delivery.delivered",
        Level = LogLevel.Information,
        Message = "Response {ResponseId} of workspace {WorkspaceId} delivered in attempt {Attempt}")]
    public static partial void Delivered(this ILogger logger, Guid workspaceId, Guid responseId, int attempt);

    [LoggerMessage(
        EventName = "delivery.attempt_failed",
        Level = LogLevel.Warning,
        Message = "Attempt {Attempt} to deliver response {ResponseId} of workspace {WorkspaceId} failed: {Outcome}")]
    public static partial void AttemptFailed(
        this ILogger logger, Guid workspaceId, Guid responseId, int attempt, string outcome);

    [LoggerMessage(
        EventName = "delivery.needs_attention",
        Level = LogLevel.Error,
        Message = "Response {ResponseId} of workspace {WorkspaceId} is not delivered after attempt {Attempt}: {Outcome}")]
    public static partial void NeedsAttention(
        this ILogger logger, Guid workspaceId, Guid responseId, int attempt, string outcome);

    [LoggerMessage(
        EventName = "delivery.failed",
        Level = LogLevel.Error,
        Message = "The delivery of response {ResponseId} of workspace {WorkspaceId} failed unexpectedly")]
    public static partial void DeliveryFailed(
        this ILogger logger, Exception exception, Guid workspaceId, Guid responseId);

    [LoggerMessage(
        EventName = "delivery.worker_failed",
        Level = LogLevel.Error,
        Message = "The delivery worker failed and continues")]
    public static partial void WorkerFailed(this ILogger logger, Exception exception);

    [LoggerMessage(
        EventName = "delivery.retried",
        Level = LogLevel.Information,
        Message = "Staff {StaffId} retried the delivery of response {ResponseId} in workspace {WorkspaceId}")]
    public static partial void Retried(this ILogger logger, Guid workspaceId, Guid responseId, Guid staffId);

    /// <summary>A code or an answer that the provider does not document. Somebody must look at our adapter.</summary>
    [LoggerMessage(
        EventName = "lookup.unexpected_reply",
        Level = LogLevel.Error,
        Message = "The medication search gave an unexpected reply: {Outcome}")]
    public static partial void UnexpectedLookupReply(this ILogger logger, string outcome);
}

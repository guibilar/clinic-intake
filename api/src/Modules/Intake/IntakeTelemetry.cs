using System.Diagnostics.Metrics;
using ClinicIntake.FormEngine;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Intake;

/// <summary>Counts, durations, and codes only. A label never holds an ID or anything that a patient typed.</summary>
internal static class IntakeMetrics
{
    private static readonly Meter Meter = new("ClinicIntake.Intake");
    private static readonly Counter<long> StartedCount = Meter.CreateCounter<long>("intake.responses.started");
    private static readonly Counter<long> SubmittedCount = Meter.CreateCounter<long>("intake.responses.submitted");
    private static readonly Counter<long> ConflictCount = Meter.CreateCounter<long>("intake.save.conflicts");
    private static readonly Counter<long> FailureCount = Meter.CreateCounter<long>("intake.validation.failures");
    private static readonly Counter<long> SaveFailureCount = Meter.CreateCounter<long>("intake.save.failures");
    private static readonly Histogram<double> SaveDuration =
        Meter.CreateHistogram<double>("intake.save.duration", unit: "s");
    private static readonly Histogram<double> Evaluation =
        Meter.CreateHistogram<double>("rules.evaluation.duration", unit: "s");

    public static void Started(string form) => StartedCount.Add(1, new KeyValuePair<string, object?>("form", form));

    public static void Submitted(string form) => SubmittedCount.Add(1, new KeyValuePair<string, object?>("form", form));

    public static void Conflict() => ConflictCount.Add(1);

    /// <param name="problem">The code of the problem, or null for a save that succeeded.</param>
    public static void Saved(TimeSpan duration, string? problem)
    {
        SaveDuration.Record(duration.TotalSeconds);
        if (problem is not null)
        {
            SaveFailureCount.Add(1, new KeyValuePair<string, object?>("reason", problem));
        }
    }

    public static void Rejected(IEnumerable<AnswerError> errors)
    {
        foreach (var group in errors.GroupBy(error => error.Code))
        {
            FailureCount.Add(group.Count(), new KeyValuePair<string, object?>("rule", group.Key));
        }
    }

    public static void Evaluated(TimeSpan duration, EvaluationMode mode) => Evaluation.Record(
        duration.TotalSeconds,
        new KeyValuePair<string, object?>("operation", mode == EvaluationMode.Draft ? "save" : "submit"));
}

internal static partial class IntakeLog
{
    [LoggerMessage(
        EventName = "response.started",
        Level = LogLevel.Information,
        Message = "Response {ResponseId} started on form {FormId} version {FormVersion} in workspace {WorkspaceId}")]
    public static partial void ResponseStarted(
        this ILogger logger, Guid workspaceId, Guid formId, string formVersion, Guid responseId);

    [LoggerMessage(
        EventName = "response.submitted",
        Level = LogLevel.Information,
        Message = "Response {ResponseId} submitted on form {FormId} version {FormVersion} in workspace {WorkspaceId}")]
    public static partial void ResponseSubmitted(
        this ILogger logger, Guid workspaceId, Guid formId, string formVersion, Guid responseId);
}

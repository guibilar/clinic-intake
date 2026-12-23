using System.Diagnostics;
using System.Text.Json;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake.Persistence;
using ClinicIntake.Modules.Integrations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ClinicIntake.Modules.Intake;

/// <summary>One category for the log entries of this module.</summary>
internal sealed class IntakeEvents;

internal static class IntakeEndpoints
{
    /// <summary>
    /// A draft can break these limits, so that one wrong number does not stop the save of all other answers.
    /// A submission cannot.
    /// </summary>
    private static readonly HashSet<string> AllowedInDraft =
    [
        AnswerErrors.AboveMaximum,
        AnswerErrors.BelowMinimum,
        AnswerErrors.InFuture,
        AnswerErrors.TooLong,
        AnswerErrors.TooManyDecimals,
    ];

    public static async Task<Results<Created<ResponseView>, ProblemHttpResult>> StartAsync(
        StartRequest request,
        IFormCatalog catalog,
        PatientSessions sessions,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        WorkspaceLimits limits,
        TimeProvider time,
        HttpResponse http,
        ILogger<IntakeEvents> logger,
        CancellationToken cancellationToken)
    {
        if (await catalog.FindActiveAsync(request.FormId, cancellationToken) is not { } form)
        {
            return Problems.NotFound();
        }
        if (limits.Responses != int.MaxValue && await database.Responses.CountAsync(
            response => response.WorkspaceId == workspace.Id, cancellationToken) >= limits.Responses)
        {
            return Problems.WorkspaceFull();
        }
        var response = new Response
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspace.Id,
            FormVersionId = form.VersionId,
            Answers = "[]",
            Revision = 1,
            StartedAt = time.GetUtcNow(),
        };
        database.Responses.Add(response);
        var expiresAt = await sessions.StartAsync(response, cancellationToken);

        IntakeMetrics.Started(form.Slug);
        logger.ResponseStarted(workspace.Id, form.FormId, form.Definition.Version, response.Id);
        SetRevision(http, response);
        return TypedResults.Created("/api/responses/current", View(response, form, expiresAt));
    }

    /// <summary>204 without a session: "nothing started yet" is a normal answer, not an error.</summary>
    public static async Task<Results<Ok<ResponseView>, NoContent>> GetCurrentAsync(
        PatientSessions sessions, IFormCatalog catalog, HttpResponse http, CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(cancellationToken) is not { } current)
        {
            return TypedResults.NoContent();
        }
        var form = await FormOfAsync(catalog, current.Response.FormVersionId, cancellationToken);
        SetRevision(http, current.Response);
        return TypedResults.Ok(View(current.Response, form, current.ExpiresAt));
    }

    public static async Task<Results<NoContent, ProblemHttpResult>> SaveAsync(
        AnswersRequest request,
        PatientSessions sessions,
        IFormCatalog catalog,
        IntakeDbContext database,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(cancellationToken) is not var (response, _))
        {
            return NoSession();
        }
        if (response.SubmittedAt is not null)
        {
            return Problems.Of(StatusCodes.Status409Conflict, "response_submitted");
        }
        if (RevisionProblem(http.Request, response) is { } problem)
        {
            return problem;
        }

        var form = await FormOfAsync(catalog, response.FormVersionId, cancellationToken);
        var rejected = Evaluate(form, request.Answers, EvaluationMode.Draft, time).Errors
            .Where(error => !AllowedInDraft.Contains(error.Code))
            .ToList();
        if (rejected.Count > 0)
        {
            return Rejected(rejected);
        }

        response.Answers = JsonSerializer.Serialize(request.Answers, FormJson.Options);
        response.Revision++;
        if (!await TrySaveAsync(database, cancellationToken))
        {
            return OldRevision();
        }
        SetRevision(http.Response, response);
        return TypedResults.NoContent();
    }

    /// <summary>Submits the saved answers. A second request gets the first result.</summary>
    public static async Task<Results<Ok<ResponseView>, ProblemHttpResult>> SubmitAsync(
        PatientSessions sessions,
        IFormCatalog catalog,
        IntakeDbContext database,
        TimeProvider time,
        IAuditLog audit,
        IDeliveryOutbox deliveries,
        HttpContext http,
        ILogger<IntakeEvents> logger,
        CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(cancellationToken) is not var (response, expiresAt))
        {
            return NoSession();
        }
        var form = await FormOfAsync(catalog, response.FormVersionId, cancellationToken);
        if (response.SubmittedAt is not null)
        {
            return Submitted(response);
        }
        if (RevisionProblem(http.Request, response) is { } problem)
        {
            return problem;
        }

        var result = Evaluate(form, ReadAnswers(response), EvaluationMode.Submit, time);
        if (result.Errors.Count > 0)
        {
            return Rejected(result.Errors);
        }

        response.Submit(result.Flags, time.GetUtcNow());
        if (!await TrySubmitAsync())
        {
            // Another request was first. When it was the same submission, its result is also the answer to this one.
            database.ChangeTracker.Clear();
            return await sessions.FindAsync(cancellationToken) is var (winner, _) && winner.SubmittedAt is not null
                ? Submitted(winner)
                : OldRevision();
        }

        IntakeMetrics.Submitted(form.Slug);
        logger.ResponseSubmitted(response.WorkspaceId, form.FormId, form.Definition.Version, response.Id);
        return Submitted(response);

        async Task<bool> TrySubmitAsync()
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            if (!await TrySaveAsync(database, cancellationToken))
            {
                return false;
            }
            await RecordSubmissionAsync(database, audit, deliveries, response, form, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        Ok<ResponseView> Submitted(Response submitted)
        {
            SetRevision(http.Response, submitted);
            return TypedResults.Ok(View(submitted, form, expiresAt));
        }
    }

    /// <summary>The audit entry and the delivery to the health record, in the open transaction of the submission.</summary>
    internal static async Task RecordSubmissionAsync(
        IntakeDbContext database, IAuditLog audit, IDeliveryOutbox deliveries, Response response, PublishedForm form,
        CancellationToken cancellationToken)
    {
        var entry = new AuditEvent(AuditActions.ResponseSubmitted, response.Id, form.Slug, form.Number);
        await audit.AddAsync(database, staff: null, entry, cancellationToken);
        await deliveries.AddAsync(database, response.Id, form.Slug, form.Number, cancellationToken);
    }

    internal static async Task<PublishedForm> FormOfAsync(
        IFormCatalog catalog, Guid versionId, CancellationToken cancellationToken) =>
        await catalog.FindVersionAsync(versionId, cancellationToken)
            ?? throw new InvalidOperationException("The form version of a response is missing.");

    internal static Evaluation Evaluate(
        PublishedForm form, IReadOnlyList<ResponseItem> answers, EvaluationMode mode, TimeProvider time)
    {
        // The server does not know where the patient is, so it takes the latest date on Earth. The page is exact.
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime.AddHours(14));
        var start = Stopwatch.GetTimestamp();
        var result = FormEvaluator.Evaluate(form.Definition, answers, mode, today);
        IntakeMetrics.Evaluated(Stopwatch.GetElapsedTime(start), mode);
        return result;
    }

    internal static IReadOnlyList<ResponseItem> ReadAnswers(Response response) =>
        JsonSerializer.Deserialize<IReadOnlyList<ResponseItem>>(response.Answers, FormJson.Options)!;

    private static ResponseView View(Response response, PublishedForm form, DateTimeOffset expiresAt) => new(
        response.Id, form.VersionId, form.Definition.Title, ReadAnswers(response), response.SubmittedAt, expiresAt);

    /// <summary>False when another request changed the response first.</summary>
    private static async Task<bool> TrySaveAsync(IntakeDbContext database, CancellationToken cancellationToken)
    {
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            return false;
        }
    }

    /// <summary>In a submission, the flags of the other request can fail before the revision does.</summary>
    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static void SetRevision(HttpResponse http, Response response) =>
        http.Headers.ETag = TagOf(response);

    private static string TagOf(Response response) => Revisions.TagOf(response.Id, response.Revision);

    private static ProblemHttpResult? RevisionProblem(HttpRequest request, Response response)
    {
        var problem = Revisions.Check(request, TagOf(response));
        if (problem?.StatusCode == StatusCodes.Status412PreconditionFailed)
        {
            IntakeMetrics.Conflict();
        }
        return problem;
    }

    private static ProblemHttpResult OldRevision()
    {
        IntakeMetrics.Conflict();
        return Problems.OldRevision();
    }

    private static ProblemHttpResult NoSession() => Problems.Of(StatusCodes.Status401Unauthorized, "no_session");

    private static ProblemHttpResult Rejected(IReadOnlyCollection<AnswerError> errors)
    {
        IntakeMetrics.Rejected(errors);
        return Problems.Rejected("answers_rejected", errors);
    }
}

public sealed record StartRequest(Guid FormId);

public sealed record AnswersRequest(IReadOnlyList<ResponseItem> Answers);

/// <param name="Id">Tells a client whether two replies are about the same response. It gives no access.</param>
/// <param name="SubmittedAt">Missing while the response is a draft.</param>
/// <param name="ExpiresAt">After this time, the browser has no access to the response.</param>
public sealed record ResponseView(
    Guid Id,
    Guid FormVersionId,
    string FormTitle,
    IReadOnlyList<ResponseItem> Answers,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset ExpiresAt);

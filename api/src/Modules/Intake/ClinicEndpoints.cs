using System.Text;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Intake;

/// <summary>Submitted responses, for clinicians. Nobody at the clinic sees a draft.</summary>
internal static class ClinicEndpoints
{
    public const string FhirJson = "application/fhir+json";
    private const string AnyFlag = "any";

    /// <summary>
    /// Shows no answer, and also no flag message, because a message says what the patient answered. So a list is not a
    /// read for the audit log.
    /// </summary>
    /// <param name="form">Only responses to this form, in any version.</param>
    /// <param name="from">Only responses that were submitted at this time or later.</param>
    /// <param name="before">Only responses that were submitted earlier than this time.</param>
    /// <param name="flag">"any", or "important" for responses with an important flag.</param>
    /// <param name="cursor">Where the earlier page ended.</param>
    /// <param name="limit">At most 100.</param>
    /// <param name="catalog">Gives the title of each version.</param>
    /// <param name="database">The responses.</param>
    /// <param name="workspace">The clinic.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    public static async Task<Results<Ok<Page<ResponseSummary>>, ProblemHttpResult>> ListAsync(
        Guid? form,
        DateTimeOffset? from,
        DateTimeOffset? before,
        string? flag,
        PageCursor? cursor,
        int? limit,
        IFormCatalog catalog,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        CancellationToken cancellationToken)
    {
        if (flag is not (null or AnyFlag or ResponseFlag.Important))
        {
            return Problems.Of(StatusCodes.Status400BadRequest, "malformed_request");
        }

        var size = PageCursor.SizeOf(limit);
        var responses = Submitted(database, workspace);
        if (form is { } formId)
        {
            var versions = await catalog.FindVersionIdsAsync(formId, cancellationToken);
            responses = responses.Where(response => versions.Contains(response.FormVersionId));
        }
        if (from?.ToUniversalTime() is { } first)
        {
            responses = responses.Where(response => response.SubmittedAt >= first);
        }
        if (before?.ToUniversalTime() is { } end)
        {
            responses = responses.Where(response => response.SubmittedAt < end);
        }
        if (flag is not null)
        {
            responses = responses.Where(response =>
                response.Flags.Any(raised => flag == AnyFlag || raised.Severity == flag));
        }
        if (cursor is { } last)
        {
            responses = responses.Where(response => EF.Functions.LessThan(
                ValueTuple.Create(response.SubmittedAt!.Value, response.Id), ValueTuple.Create(last.Time, last.Id)));
        }
        var rows = await responses
            .OrderByDescending(response => response.SubmittedAt).ThenByDescending(response => response.Id)
            .Take(size + 1)
            .Select(response => new
            {
                response.Id,
                response.FormVersionId,
                SubmittedAt = response.SubmittedAt!.Value,
                response.ReviewedAt,
                response.ReviewedBy,
                Flags = response.Flags.Count,
                Important = response.Flags.Count(raised => raised.Severity == ResponseFlag.Important),
            })
            .ToListAsync(cancellationToken);

        var summaries = new List<ResponseSummary>(rows.Count);
        foreach (var row in rows)
        {
            var version = await IntakeEndpoints.FormOfAsync(catalog, row.FormVersionId, cancellationToken);
            summaries.Add(new ResponseSummary(
                row.Id, version.Definition.Title, version.Number, row.SubmittedAt, row.ReviewedAt, row.ReviewedBy,
                row.Important, row.Flags - row.Important));
        }
        return TypedResults.Ok(
            PageCursor.PageOf(summaries, size, summary => new PageCursor(summary.SubmittedAt, summary.Id)));
    }

    public static async Task<Results<Ok<ClinicResponse>, ProblemHttpResult>> ReadAsync(
        Guid id,
        IFormCatalog catalog,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        ICurrentStaff staff,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        if (await FindAsync(id, catalog, database, workspace, cancellationToken) is not var (response, form))
        {
            return Problems.NotFound();
        }
        await AuditReadAsync(AuditActions.ResponseRead, response, form, database, staff, audit, cancellationToken);
        return TypedResults.Ok(new ClinicResponse(
            response.Id,
            form.VersionId,
            form.Definition.Title,
            form.Number,
            response.SubmittedAt!.Value,
            response.ReviewedAt,
            response.ReviewedBy,
            [.. response.Flags.OrderBy(flag => flag.Position)
                .Select(flag => new Flag(flag.LinkId, flag.Severity, flag.Message))],
            IntakeEndpoints.ReadAnswers(response)));
    }

    /// <summary>The first review counts. A second one gets its result, and creates no second audit entry.</summary>
    public static async Task<Results<Ok<Review>, ProblemHttpResult>> ReviewAsync(
        Guid id,
        IFormCatalog catalog,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        ICurrentStaff staff,
        TimeProvider time,
        IAuditLog audit,
        ILogger<IntakeEvents> logger,
        CancellationToken cancellationToken)
    {
        // Before the transaction, because it can need a second connection.
        if (await FindAsync(id, catalog, database, workspace, cancellationToken) is not var (response, form))
        {
            return Problems.NotFound();
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();
        var name = staff.Name;
        // Two clinicians can do this at the same time. The database lets only one of them change the row.
        var changed = await Submitted(database, workspace)
            .Where(candidate => candidate.Id == id && candidate.ReviewedAt == null)
            .ExecuteUpdateAsync(
                set => set.SetProperty(candidate => candidate.ReviewedAt, now)
                    .SetProperty(candidate => candidate.ReviewedBy, name),
                cancellationToken);
        if (changed > 0)
        {
            await audit.AddAsync(
                database, staff, EntryOf(AuditActions.ResponseReviewed, response, form), cancellationToken);
        }
        var review = await Submitted(database, workspace)
            .Where(candidate => candidate.Id == id)
            .Select(candidate => new Review(candidate.ReviewedAt!.Value, candidate.ReviewedBy!))
            .SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (changed > 0)
        {
            logger.ResponseReviewed(workspace.Id, id, staff.Id);
        }
        return TypedResults.Ok(review);
    }

    /// <summary>For another system. The answers leave the clinic with it, so it has its own action in the audit log.</summary>
    public static async Task<IResult> ExportAsync(
        Guid id,
        IFormCatalog catalog,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        ICurrentStaff staff,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        if (await FindAsync(id, catalog, database, workspace, cancellationToken) is not var (response, form))
        {
            return Problems.NotFound();
        }
        var resource = FhirResponse.Write(
            form.Definition, response.Id, response.SubmittedAt!.Value, IntakeEndpoints.ReadAnswers(response));
        await AuditReadAsync(AuditActions.ResponseExported, response, form, database, staff, audit, cancellationToken);
        return TypedResults.File(
            Encoding.UTF8.GetBytes(resource.ToJsonString()), FhirJson, $"{form.Slug}-{response.Id}.json");
    }

    private static IQueryable<Response> Submitted(IntakeDbContext database, ICurrentWorkspace workspace) =>
        database.Responses.AsNoTracking()
            .Where(response => response.WorkspaceId == workspace.Id && response.SubmittedAt != null);

    private static async Task<(Response Response, PublishedForm Form)?> FindAsync(
        Guid id,
        IFormCatalog catalog,
        IntakeDbContext database,
        ICurrentWorkspace workspace,
        CancellationToken cancellationToken) =>
        await Submitted(database, workspace).Include(response => response.Flags)
            .SingleOrDefaultAsync(response => response.Id == id, cancellationToken) is { } response
            ? (response, await IntakeEndpoints.FormOfAsync(catalog, response.FormVersionId, cancellationToken))
            : null;

    /// <summary>Commits the entry before anybody sees an answer. Without an entry, there is no answer.</summary>
    private static async Task AuditReadAsync(
        string action,
        Response response,
        PublishedForm form,
        IntakeDbContext database,
        ICurrentStaff staff,
        IAuditLog audit,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await audit.AddAsync(database, staff, EntryOf(action, response, form), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static AuditEvent EntryOf(string action, Response response, PublishedForm form) =>
        new(action, response.Id, form.Slug, form.Number);
}

/// <param name="FormTitle">In the version that the patient answered.</param>
/// <param name="ReviewedAt">Missing until a clinician marks the response as reviewed.</param>
/// <param name="ReviewedBy">The name of that clinician.</param>
/// <param name="ImportantFlags">The number of flags with the severity "important".</param>
/// <param name="OtherFlags">The number of all other flags.</param>
public sealed record ResponseSummary(
    Guid Id,
    string FormTitle,
    int FormVersion,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt,
    string? ReviewedBy,
    int ImportantFlags,
    int OtherFlags);

/// <param name="FormVersionId">Gives the questions as the patient saw them, with <c>GET /api/form-versions/{id}</c>.</param>
/// <param name="ReviewedAt">Missing until a clinician marks the response as reviewed.</param>
/// <param name="ReviewedBy">The name of that clinician.</param>
/// <param name="Flags">As they were at the submission, in form order.</param>
public sealed record ClinicResponse(
    Guid Id,
    Guid FormVersionId,
    string FormTitle,
    int FormVersion,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt,
    string? ReviewedBy,
    IReadOnlyList<Flag> Flags,
    IReadOnlyList<ResponseItem> Answers);

public sealed record Review(DateTimeOffset ReviewedAt, string ReviewedBy);

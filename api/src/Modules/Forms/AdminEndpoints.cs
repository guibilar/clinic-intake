using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ClinicIntake.Modules.Forms;

/// <summary>Drafts of forms and of shared sections. Both work in the same way.</summary>
internal static partial class AdminEndpoints
{
    private const int MaxNewTitleLength = 200;

    public static async Task<Ok<List<AdminForm>>> ListFormsAsync(
        FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken) =>
        TypedResults.Ok(await (
            from form in database.Forms
            join draft in database.FormDrafts on form.Id equals draft.OwnerId
            where form.WorkspaceId == workspace.Id
            orderby form.Slug
            select new AdminForm(
                form.Id,
                form.Slug,
                draft.Title,
                database.Versions.Where(version => version.Id == form.ActiveVersionId)
                    .Select(version => (int?)version.Number).SingleOrDefault()))
            .ToListAsync(cancellationToken));

    public static async Task<Ok<List<AdminSection>>> ListSectionsAsync(
        FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken) =>
        TypedResults.Ok(await (
            from section in database.Sections
            join draft in database.SectionDrafts on section.Id equals draft.OwnerId
            where section.WorkspaceId == workspace.Id
            orderby section.Slug
            select new AdminSection(
                section.Id,
                section.Slug,
                draft.Title,
                database.SectionVersions.Where(version => version.SectionId == section.Id)
                    .Max(version => (int?)version.Number)))
            .ToListAsync(cancellationToken));

    public static async Task<Results<Created<CreatedDraft>, ProblemHttpResult>> CreateFormAsync(
        CreateDraft request, FormsDbContext database, ICurrentWorkspace workspace, WorkspaceLimits limits,
        CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        database.Forms.Add(new Form { Id = id, WorkspaceId = workspace.Id, Slug = request.Slug });
        database.FormDrafts.Add(
            new FormDraft { OwnerId = id, WorkspaceId = workspace.Id, Title = request.Title, Item = "[]" });
        return await CreateAsync(
            database, workspace.Id, limits, request, id, $"/api/admin/forms/{id}/draft", cancellationToken);
    }

    public static async Task<Results<Created<CreatedDraft>, ProblemHttpResult>> CreateSectionAsync(
        CreateDraft request, FormsDbContext database, ICurrentWorkspace workspace, WorkspaceLimits limits,
        CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        database.Sections.Add(new Section { Id = id, WorkspaceId = workspace.Id, Slug = request.Slug });
        database.SectionDrafts.Add(
            new SectionDraft { OwnerId = id, WorkspaceId = workspace.Id, Title = request.Title, Item = "[]" });
        return await CreateAsync(
            database, workspace.Id, limits, request, id, $"/api/admin/sections/{id}/draft", cancellationToken);
    }

    public static async Task<Results<Ok<DraftContent>, ProblemHttpResult>> GetDraftAsync<TDraft>(
        Guid id,
        FormsDbContext database,
        ICurrentWorkspace workspace,
        HttpResponse response,
        CancellationToken cancellationToken)
        where TDraft : Draft
    {
        if (await FindDraftAsync<TDraft>(database, workspace, id, cancellationToken) is not { } draft)
        {
            return Problems.NotFound();
        }
        response.Headers.ETag = TagOf(draft);
        return TypedResults.Ok(DraftContent.Of(draft));
    }

    public static async Task<Results<NoContent, ProblemHttpResult>> SaveDraftAsync<TDraft>(
        Guid id,
        DraftContent content,
        FormsDbContext database,
        ICurrentWorkspace workspace,
        HttpContext http,
        CancellationToken cancellationToken)
        where TDraft : Draft
    {
        if (await FindDraftAsync<TDraft>(database, workspace, id, cancellationToken) is not { } draft)
        {
            return Problems.NotFound();
        }
        if (Revisions.Check(http.Request, TagOf(draft)) is { } problem)
        {
            return problem;
        }
        if (!DraftJson.IsStorable(content))
        {
            return Problems.Of(StatusCodes.Status422UnprocessableEntity, "draft_rejected");
        }
        draft.Title = content.Title;
        draft.Item = content.Item.ToJsonString();
        draft.Revision++;
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.OldRevision();
        }
        http.Response.Headers.ETag = TagOf(draft);
        return TypedResults.NoContent();
    }

    /// <summary>The problems that stop a publication of the saved draft.</summary>
    public static async Task<Results<Ok<DraftCheck>, ProblemHttpResult>> CheckFormAsync(
        Guid id, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        if (await FindDraftAsync<FormDraft>(database, workspace, id, cancellationToken) is not { } draft)
        {
            return Problems.NotFound();
        }
        var form = await database.Forms.AsNoTracking().SingleAsync(form => form.Id == id, cancellationToken);
        var content = DraftContent.Of(draft);
        var composed = await FormComposer.ComposeAsync(
            database, form, number: 1, content.Title, content.Item, cancellationToken);
        return TypedResults.Ok(DraftCheck.Of(composed.Errors));
    }

    /// <inheritdoc cref="CheckFormAsync"/>
    public static async Task<Results<Ok<DraftCheck>, ProblemHttpResult>> CheckSectionAsync(
        Guid id, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        if (await FindDraftAsync<SectionDraft>(database, workspace, id, cancellationToken) is not { } draft)
        {
            return Problems.NotFound();
        }
        var content = DraftContent.Of(draft);
        return TypedResults.Ok(DraftCheck.Of(FormComposer.ComposeSection(content.Title, content.Item).Errors));
    }

    public static string TagOf(Draft draft) => Revisions.TagOf(draft.OwnerId, draft.Revision);

    private static Task<TDraft?> FindDraftAsync<TDraft>(
        FormsDbContext database, ICurrentWorkspace workspace, Guid ownerId, CancellationToken cancellationToken)
        where TDraft : Draft =>
        database.Set<TDraft>().SingleOrDefaultAsync(
            draft => draft.OwnerId == ownerId && draft.WorkspaceId == workspace.Id, cancellationToken);

    private static async Task<Results<Created<CreatedDraft>, ProblemHttpResult>> CreateAsync(
        FormsDbContext database, Guid workspaceId, WorkspaceLimits limits, CreateDraft request, Guid id,
        string location,
        CancellationToken cancellationToken)
    {
        if (request.Slug.Length > Form.MaxSlugLength || !SlugPattern().IsMatch(request.Slug))
        {
            return Problems.Of(StatusCodes.Status422UnprocessableEntity, "slug_rejected");
        }
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > MaxNewTitleLength)
        {
            return Problems.Of(StatusCodes.Status422UnprocessableEntity, "title_rejected");
        }
        if (await IsFullAsync(database, workspaceId, limits, cancellationToken))
        {
            return Problems.WorkspaceFull();
        }
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Of(StatusCodes.Status409Conflict, "slug_taken");
        }
        return TypedResults.Created(location, new CreatedDraft(id));
    }

    private static async Task<bool> IsFullAsync(
        FormsDbContext database, Guid workspaceId, WorkspaceLimits limits, CancellationToken cancellationToken) =>
        limits.Definitions != int.MaxValue
        && await database.Forms.CountAsync(form => form.WorkspaceId == workspaceId, cancellationToken)
            + await database.Sections.CountAsync(section => section.WorkspaceId == workspaceId, cancellationToken)
            >= limits.Definitions;

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex SlugPattern();
}

/// <param name="ActiveVersion">Missing while patients cannot see the form.</param>
public sealed record AdminForm(Guid Id, string Slug, string Title, int? ActiveVersion);

/// <param name="LatestVersion">Missing before the first publication.</param>
public sealed record AdminSection(Guid Id, string Slug, string Title, int? LatestVersion);

/// <param name="Slug">The permanent name in addresses: lower case letters, digits, and hyphens.</param>
public sealed record CreateDraft(string Slug, string Title);

public sealed record CreatedDraft(Guid Id);

/// <param name="Errors">Empty when the draft can be published.</param>
public sealed record DraftCheck(IReadOnlyList<DefinitionError> Errors)
{
    internal static DraftCheck Of(IEnumerable<DefinitionError> errors) => new([.. errors.Take(Problems.MaxErrors)]);
}

using System.Text;
using System.Text.Json.Nodes;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms;

/// <summary>
/// Versions of forms and of shared sections. Each change locks the row of its form or section first, so two admins
/// cannot create the same version number.
/// </summary>
internal sealed class PublishingEndpoints(
    FormsDbContext database,
    ICurrentWorkspace workspace,
    WorkspaceLimits limits,
    ICurrentStaff staff,
    TimeProvider time,
    IAuditLog audit,
    FormsEvents events)
{
    public static Task<Results<Created<PublishedVersion>, ProblemHttpResult>> PublishFormAsync(
        Guid id, PublishingEndpoints publishing, HttpRequest request, CancellationToken cancellationToken) =>
        publishing.PublishFormAsync(id, request, cancellationToken);

    public static Task<Results<Created<PublishedVersion>, ProblemHttpResult>> PublishSectionAsync(
        Guid id, PublishingEndpoints publishing, HttpRequest request, CancellationToken cancellationToken) =>
        publishing.PublishSectionAsync(id, request, cancellationToken);

    public static Task<Results<NoContent, ProblemHttpResult>> ActivateAsync(
        Guid id, ActivateRequest body, PublishingEndpoints publishing, CancellationToken cancellationToken) =>
        publishing.ActivateAsync(id, body.VersionId, cancellationToken);

    public static Task<Results<Ok<List<DependentForm>>, ProblemHttpResult>> PublishDependentsAsync(
        Guid id, PublishDependentsRequest body, PublishingEndpoints publishing, CancellationToken cancellationToken) =>
        publishing.PublishDependentsAsync(id, body.SectionVersion, cancellationToken);

    public static async Task<Results<Ok<List<FormVersionSummary>>, ProblemHttpResult>> ListFormVersionsAsync(
        Guid id, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        if (await database.Forms.AsNoTracking().SingleOrDefaultAsync(
            form => form.Id == id && form.WorkspaceId == workspace.Id, cancellationToken) is not { } form)
        {
            return Problems.NotFound();
        }
        return TypedResults.Ok(await database.Versions
            .Where(version => version.FormId == id)
            .OrderByDescending(version => version.Number)
            .Take(MaxVersions)
            .Select(version => new FormVersionSummary(
                version.Id, version.Number, version.PublishedAt, version.PublishedBy, version.Id == form.ActiveVersionId))
            .ToListAsync(cancellationToken));
    }

    public static async Task<Results<Ok<List<SectionVersionSummary>>, ProblemHttpResult>> ListSectionVersionsAsync(
        Guid id, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        if (!await database.Sections.AnyAsync(
            section => section.Id == id && section.WorkspaceId == workspace.Id, cancellationToken))
        {
            return Problems.NotFound();
        }
        return TypedResults.Ok(await database.SectionVersions
            .Where(version => version.SectionId == id)
            .OrderByDescending(version => version.Number)
            .Take(MaxVersions)
            .Select(version => new SectionVersionSummary(version.Number, version.PublishedAt, version.PublishedBy))
            .ToListAsync(cancellationToken));
    }

    /// <summary>What the admin published, with references to shared sections, so it compares with a draft.</summary>
    public static async Task<Results<Ok<DraftContent>, ProblemHttpResult>> GetFormVersionAsync(
        Guid id, int number, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        var version = await (
            from form in database.Forms
            join published in database.Versions on form.Id equals published.FormId
            where form.Id == id && form.WorkspaceId == workspace.Id && published.Number == number
            select new { published.Definition, published.SourceItem }).SingleOrDefaultAsync(cancellationToken);
        return version is null
            ? Problems.NotFound()
            : TypedResults.Ok(new DraftContent(
                (string)JsonNode.Parse(version.Definition)!["title"]!, JsonNode.Parse(version.SourceItem)!.AsArray()));
    }

    public static async Task<Results<Ok<DraftContent>, ProblemHttpResult>> GetSectionVersionAsync(
        Guid id, int number, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        var version = await (
            from section in database.Sections
            join published in database.SectionVersions on section.Id equals published.SectionId
            where section.Id == id && section.WorkspaceId == workspace.Id && published.Number == number
            select new { published.Title, published.Item }).SingleOrDefaultAsync(cancellationToken);
        return version is null
            ? Problems.NotFound()
            : TypedResults.Ok(new DraftContent(version.Title, JsonNode.Parse(version.Item)!.AsArray()));
    }

    /// <summary>The forms whose patients still see an older version of the section.</summary>
    public static async Task<Results<Ok<List<DependentForm>>, ProblemHttpResult>> ListDependentsAsync(
        Guid id, FormsDbContext database, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        if (!await database.Sections.AnyAsync(
            section => section.Id == id && section.WorkspaceId == workspace.Id, cancellationToken))
        {
            return Problems.NotFound();
        }
        return TypedResults.Ok(await FindDependents(database, id).ToListAsync(cancellationToken));
    }

    /// <summary>The newest versions. More of them need pages, which no form needs yet.</summary>
    private const int MaxVersions = 100;

    private async Task<Results<Created<PublishedVersion>, ProblemHttpResult>> PublishFormAsync(
        Guid id, HttpRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockFormAsync(id, cancellationToken) is not { } form)
        {
            return Problems.NotFound();
        }
        var draft = await database.FormDrafts.AsNoTracking()
            .SingleAsync(draft => draft.OwnerId == id, cancellationToken);
        if (Revisions.Check(request, AdminEndpoints.TagOf(draft)) is { } problem)
        {
            return problem;
        }

        var number = await NextNumberAsync(form, cancellationToken);
        var content = DraftContent.Of(draft);
        var composed = await FormComposer.ComposeAsync(
            database, form, number, content.Title, content.Item, cancellationToken);
        if (composed.Definition is not { } definition)
        {
            return Problems.Rejected("definition_rejected", composed.Errors);
        }
        var active = await database.Versions.AsNoTracking()
            .SingleOrDefaultAsync(version => version.Id == form.ActiveVersionId, cancellationToken);
        if (active is not null && IsSameContent(definition, active)
            && await HasSameSectionsAsync(active, composed.Sections, cancellationToken))
        {
            // Also the second click of a double click.
            return Problems.Of(StatusCodes.Status409Conflict, "no_changes");
        }

        if (await IsFullAsync(more: 1, cancellationToken))
        {
            return Problems.WorkspaceFull();
        }
        var version = Add(form, number, definition, content.Item, composed.Sections);
        await SaveAndActivateAsync([(form, version)], cancellationToken);
        await AuditAsync(AuditActions.FormPublished, form.Id, form.Slug, number, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        events.FormPublished(form, number, staff.Id);
        return TypedResults.Created($"/api/form-versions/{version.Id}", new PublishedVersion(version.Id, number));
    }

    private async Task<Results<Created<PublishedVersion>, ProblemHttpResult>> PublishSectionAsync(
        Guid id, HttpRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockSectionAsync(id, cancellationToken) is not { } section)
        {
            return Problems.NotFound();
        }
        var draft = await database.SectionDrafts.AsNoTracking()
            .SingleAsync(draft => draft.OwnerId == id, cancellationToken);
        if (Revisions.Check(request, AdminEndpoints.TagOf(draft)) is { } problem)
        {
            return problem;
        }

        var content = DraftContent.Of(draft);
        var result = FormComposer.ComposeSection(content.Title, content.Item);
        if (result.Definition is not { } definition)
        {
            return Problems.Rejected("definition_rejected", result.Errors);
        }
        var item = FormComposer.ItemsOf(definition.Item[0]);
        var latest = await FindLatestAsync(id, cancellationToken);
        if (latest is not null && latest.Title == content.Title
            && JsonNode.DeepEquals(JsonNode.Parse(latest.Item), JsonNode.Parse(item)))
        {
            return Problems.Of(StatusCodes.Status409Conflict, "no_changes");
        }

        if (await IsFullAsync(more: 1, cancellationToken))
        {
            return Problems.WorkspaceFull();
        }
        var version = new SectionVersion
        {
            Id = Guid.CreateVersion7(),
            SectionId = id,
            Number = (latest?.Number ?? 0) + 1,
            Title = content.Title,
            Item = item,
            PublishedAt = time.GetUtcNow(),
            PublishedBy = staff.Name,
        };
        database.SectionVersions.Add(version);
        await database.SaveChangesAsync(cancellationToken);
        await AuditAsync(AuditActions.SectionPublished, id, section.Slug, version.Number, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        events.SectionPublished(section.WorkspaceId, id, version.Number, staff.Id);
        return TypedResults.Created(
            $"/api/admin/sections/{id}/versions", new PublishedVersion(version.Id, version.Number));
    }

    /// <summary>Only moves a pointer. No version changes, and an open response keeps its own version.</summary>
    private async Task<Results<NoContent, ProblemHttpResult>> ActivateAsync(
        Guid id, Guid versionId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockFormAsync(id, cancellationToken) is not { } form)
        {
            return Problems.NotFound();
        }
        var numbers = await database.Versions
            .Where(version => version.FormId == id && (version.Id == versionId || version.Id == form.ActiveVersionId))
            .ToDictionaryAsync(version => version.Id, version => version.Number, cancellationToken);
        if (!numbers.TryGetValue(versionId, out var number))
        {
            return Problems.Of(StatusCodes.Status422UnprocessableEntity, "unknown_version");
        }
        if (form.ActiveVersionId is not { } before || before == versionId)
        {
            return TypedResults.NoContent();
        }

        form.ActiveVersionId = versionId;
        await database.SaveChangesAsync(cancellationToken);
        var isRollback = number < numbers[before];
        await AuditAsync(
            isRollback ? AuditActions.FormRolledBack : AuditActions.FormActivated,
            id, form.Slug, number, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (isRollback)
        {
            events.FormRolledBack(form, number, staff.Id);
        }
        else
        {
            events.FormActivated(form.WorkspaceId, form.Id, number, staff.Id);
        }
        return TypedResults.NoContent();
    }

    /// <summary>
    /// Publishes each affected form again with the new version of the section, or none of them. A new version starts
    /// from what patients see now, so an unfinished draft stays unpublished. The draft also gets the new section.
    /// </summary>
    private async Task<Results<Ok<List<DependentForm>>, ProblemHttpResult>> PublishDependentsAsync(
        Guid sectionId, int sectionVersion, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockSectionAsync(sectionId, cancellationToken) is not { } section)
        {
            return Problems.NotFound();
        }
        if ((await FindLatestAsync(sectionId, cancellationToken))?.Number != sectionVersion)
        {
            // Another admin published the section again, and this one has not seen that.
            return Problems.Of(StatusCodes.Status409Conflict, "not_latest_version");
        }

        var pin = new SectionPin(section.Slug, sectionVersion);
        var published = new List<(Form Form, FormVersion Version)>();
        var errors = new List<DependentError>();
        // In one order, so that two bulk publications cannot wait for each other.
        foreach (var dependent in (await FindDependents(database, sectionId).ToListAsync(cancellationToken))
            .OrderBy(dependent => dependent.Id))
        {
            var form = (await LockFormAsync(dependent.Id, cancellationToken))!;
            var active = await database.Versions.AsNoTracking()
                .SingleAsync(version => version.Id == form.ActiveVersionId, cancellationToken);
            var source = JsonNode.Parse(active.SourceItem)!.AsArray();
            if (!Repin(source, pin))
            {
                // Another admin published this form while it was not locked yet.
                continue;
            }
            var number = await NextNumberAsync(form, cancellationToken);
            var composed = await FormComposer.ComposeAsync(
                database, form, number, TitleOf(active), source, cancellationToken);
            if (composed.Definition is not { } definition)
            {
                errors.AddRange(composed.Errors.Select(error => new DependentError(form.Id, error.Code, error.LinkId)));
                continue;
            }
            published.Add((form, Add(form, number, definition, source, composed.Sections)));

            var draft = await database.FormDrafts
                .FromSql($"SELECT * FROM forms.form_draft WHERE form_id = {form.Id} FOR UPDATE")
                .SingleAsync(cancellationToken);
            var draftItems = JsonNode.Parse(draft.Item)!.AsArray();
            if (Repin(draftItems, pin))
            {
                draft.Item = draftItems.ToJsonString();
                draft.Revision++;
            }
        }
        if (errors.Count > 0)
        {
            return Problems.Rejected("definition_rejected", errors);
        }
        if (await IsFullAsync(published.Count, cancellationToken))
        {
            return Problems.WorkspaceFull();
        }

        await SaveAndActivateAsync(published, cancellationToken);
        foreach (var (form, version) in published)
        {
            await AuditAsync(AuditActions.FormPublished, form.Id, form.Slug, version.Number, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        foreach (var (form, version) in published)
        {
            events.FormPublished(form, version.Number, staff.Id);
        }
        return TypedResults.Ok(published
            .Select(row => new DependentForm(row.Form.Id, row.Form.Slug, row.Version.Number, sectionVersion))
            .ToList());
    }

    private static IQueryable<DependentForm> FindDependents(FormsDbContext database, Guid sectionId) =>
        from form in database.Forms
        join version in database.Versions on form.ActiveVersionId equals version.Id
        join link in database.FormVersionSections on version.Id equals link.FormVersionId
        join used in database.SectionVersions on link.SectionVersionId equals used.Id
        where used.SectionId == sectionId
            && used.Number < database.SectionVersions
                .Where(other => other.SectionId == sectionId).Max(other => other.Number)
        orderby form.Slug
        select new DependentForm(form.Id, form.Slug, version.Number, used.Number);

    /// <summary>Moves each older reference to this version of the section. False when there is none.</summary>
    private static bool Repin(JsonArray items, SectionPin pin)
    {
        var older = SharedSections.FindReferences(items)
            .Where(reference => SharedSections.ReadPin(reference) is { } found
                && found.Slug == pin.Slug && found.Number < pin.Number)
            .ToList();
        foreach (var reference in older)
        {
            SharedSections.SetPin(reference, pin);
        }
        return older.Count > 0;
    }

    private Task<Form?> LockFormAsync(Guid id, CancellationToken cancellationToken) =>
        database.Forms
            .FromSql($"SELECT * FROM forms.form WHERE id = {id} AND workspace_id = {workspace.Id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    private Task<Section?> LockSectionAsync(Guid id, CancellationToken cancellationToken) =>
        database.Sections
            .FromSql($"SELECT * FROM forms.section WHERE id = {id} AND workspace_id = {workspace.Id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    private Task<SectionVersion?> FindLatestAsync(Guid sectionId, CancellationToken cancellationToken) =>
        database.SectionVersions.AsNoTracking()
            .Where(version => version.SectionId == sectionId)
            .OrderByDescending(version => version.Number)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<bool> IsFullAsync(int more, CancellationToken cancellationToken) =>
        limits.Versions != int.MaxValue
        && await database.Versions.CountAsync(
                version => database.Forms.Any(form => form.Id == version.FormId && form.WorkspaceId == workspace.Id),
                cancellationToken)
            + await database.SectionVersions.CountAsync(
                version => database.Sections.Any(
                    section => section.Id == version.SectionId && section.WorkspaceId == workspace.Id),
                cancellationToken)
            + more > limits.Versions;

    private async Task<int> NextNumberAsync(Form form, CancellationToken cancellationToken) =>
        (await database.Versions.Where(version => version.FormId == form.Id)
            .MaxAsync(version => (int?)version.Number, cancellationToken) ?? 0) + 1;

    /// <summary>The number of the version is part of the definition, so it is made equal first.</summary>
    private static bool IsSameContent(FormDefinition definition, FormVersion version) =>
        FormComposer.HashOf(definition with
        {
            Version = version.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).AsSpan().SequenceEqual(version.ContentHash);

    /// <summary>
    /// A shared section can replace equal questions that an admin typed before. Patients see no difference, but from then
    /// on the form follows the section.
    /// </summary>
    private async Task<bool> HasSameSectionsAsync(
        FormVersion version, IReadOnlyList<SectionVersion> sections, CancellationToken cancellationToken)
    {
        var before = await database.FormVersionSections.Where(link => link.FormVersionId == version.Id)
            .Select(link => link.SectionVersionId).ToListAsync(cancellationToken);
        return before.ToHashSet().SetEquals(sections.Select(section => section.Id));
    }

    private static string TitleOf(FormVersion version) =>
        FormDefinitionReader.Read(Encoding.UTF8.GetBytes(version.Definition)).Definition?.Title
            ?? throw new InvalidOperationException("A published definition is not valid.");

    private FormVersion Add(
        Form form, int number, FormDefinition definition, JsonArray source, IReadOnlyList<SectionVersion> sections)
    {
        var version = new FormVersion
        {
            Id = Guid.CreateVersion7(),
            FormId = form.Id,
            Number = number,
            Definition = Encoding.UTF8.GetString(FormComposer.ToJson(definition)),
            ContentHash = FormComposer.HashOf(definition),
            SourceItem = source.ToJsonString(),
            PublishedAt = time.GetUtcNow(),
            PublishedBy = staff.Name,
        };
        database.Versions.Add(version);
        database.FormVersionSections.AddRange(sections.Select(section =>
            new FormVersionSection { FormVersionId = version.Id, SectionVersionId = section.Id }));
        return version;
    }

    private Task AuditAsync(
        string action, Guid targetId, string slug, int version, CancellationToken cancellationToken) =>
        audit.AddAsync(database, staff, new AuditEvent(action, targetId, slug, version), cancellationToken);

    /// <summary>In two steps, because a form and its version refer to each other.</summary>
    private async Task SaveAndActivateAsync(
        IReadOnlyList<(Form Form, FormVersion Version)> published, CancellationToken cancellationToken)
    {
        await database.SaveChangesAsync(cancellationToken);
        foreach (var (form, version) in published)
        {
            form.ActiveVersionId = version.Id;
        }
        await database.SaveChangesAsync(cancellationToken);
    }
}

public sealed record PublishedVersion(Guid Id, int Number);

public sealed record ActivateRequest(Guid VersionId);

/// <param name="SectionVersion">The version that the admin has seen. It must be the latest one.</param>
public sealed record PublishDependentsRequest(int SectionVersion);

/// <param name="PublishedBy">Missing for a version that came with the system.</param>
/// <param name="Active">True for the version that new patients get.</param>
public sealed record FormVersionSummary(
    Guid Id, int Number, DateTimeOffset PublishedAt, string? PublishedBy, bool Active);

/// <param name="PublishedBy">Missing for a version that came with the system.</param>
public sealed record SectionVersionSummary(int Number, DateTimeOffset PublishedAt, string? PublishedBy);

/// <param name="ActiveVersion">The version of the form that new patients get.</param>
/// <param name="SectionVersion">The version of the section in it.</param>
public sealed record DependentForm(Guid Id, string Slug, int ActiveVersion, int SectionVersion);

internal sealed record DependentError(Guid FormId, string Code, string? LinkId);

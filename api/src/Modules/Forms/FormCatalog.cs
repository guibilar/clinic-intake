using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace ClinicIntake.Modules.Forms;

/// <summary>What other modules can read about forms. It finds only forms of the current workspace.</summary>
public interface IFormCatalog
{
    /// <summary>The version that new responses use, or null when the form does not exist or has none.</summary>
    Task<PublishedForm?> FindActiveAsync(Guid formId, CancellationToken cancellationToken);

    /// <summary>What a patient can choose from.</summary>
    Task<List<PublishedForm>> ListActiveAsync(CancellationToken cancellationToken);

    Task<PublishedForm?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>For background work, which has no current workspace.</summary>
    Task<PublishedForm?> FindVersionAsync(Guid workspaceId, Guid versionId, CancellationToken cancellationToken);

    /// <summary>All versions of a form. None when the form does not exist.</summary>
    Task<List<Guid>> FindVersionIdsAsync(Guid formId, CancellationToken cancellationToken);
}

/// <param name="Definition">The complete definition, with flag rules.</param>
/// <param name="PatientJson">The definition as JSON for a patient, without flag rules.</param>
public sealed record PublishedForm(
    Guid VersionId, Guid FormId, string Slug, FormDefinition Definition, ReadOnlyMemory<byte> PatientJson)
{
    public int Number => int.Parse(Definition.Version, CultureInfo.InvariantCulture);
}

internal sealed class FormCatalog(FormsDbContext database, ICurrentWorkspace workspace, FormVersionCache cache)
    : IFormCatalog
{
    public async Task<PublishedForm?> FindActiveAsync(Guid formId, CancellationToken cancellationToken)
    {
        // Always from the database, so that a rollback works at once.
        var versionId = await database.Forms
            .Where(form => form.Id == formId && form.WorkspaceId == workspace.Id)
            .Select(form => form.ActiveVersionId)
            .SingleOrDefaultAsync(cancellationToken);
        return versionId is { } id ? await FindVersionAsync(id, cancellationToken) : null;
    }

    public async Task<List<PublishedForm>> ListActiveAsync(CancellationToken cancellationToken)
    {
        var ids = await database.Forms
            .Where(form => form.WorkspaceId == workspace.Id && form.ActiveVersionId != null)
            .OrderBy(form => form.Slug)
            .Select(form => form.Id)
            .ToListAsync(cancellationToken);
        var forms = new List<PublishedForm>(ids.Count);
        foreach (var id in ids)
        {
            if (await FindActiveAsync(id, cancellationToken) is { } form)
            {
                forms.Add(form);
            }
        }
        return forms;
    }

    public Task<List<Guid>> FindVersionIdsAsync(Guid formId, CancellationToken cancellationToken) => (
        from version in database.Versions
        join form in database.Forms on version.FormId equals form.Id
        where form.Id == formId && form.WorkspaceId == workspace.Id
        select version.Id).ToListAsync(cancellationToken);

    public Task<PublishedForm?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        FindVersionAsync(workspace.Id, versionId, cancellationToken);

    public async Task<PublishedForm?> FindVersionAsync(
        Guid workspaceId, Guid versionId, CancellationToken cancellationToken)
    {
        if (cache.Find(workspaceId, versionId) is { } cached)
        {
            return cached;
        }
        var row = await (
            from version in database.Versions
            join form in database.Forms on version.FormId equals form.Id
            where version.Id == versionId && form.WorkspaceId == workspaceId
            select new { version.FormId, form.Slug, version.Definition }).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var definition = FormDefinitionReader.Read(Encoding.UTF8.GetBytes(row.Definition)).Definition
            ?? throw new InvalidOperationException("A published definition is not valid.");
        var found = new PublishedForm(
            versionId,
            row.FormId,
            row.Slug,
            definition,
            JsonSerializer.SerializeToUtf8Bytes(definition.WithoutFlagRules(), FormJson.Options));
        cache.Add(workspaceId, found);
        return found;
    }
}

/// <summary>Published versions never change, so an entry is never old. The limit bounds the memory.</summary>
internal sealed class FormVersionCache(IConfiguration configuration) : IDisposable
{
    /// <summary>0 turns the cache off, for a load test.</summary>
    private const string LimitSetting = "Forms:CachedVersions";
    private const int DefaultLimit = 300;

    private static readonly Meter Meter = new("ClinicIntake.Forms");
    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("definitions.cache.requests");

    private readonly MemoryCache _entries = new(new MemoryCacheOptions
    {
        SizeLimit = configuration.GetValue(LimitSetting, DefaultLimit),
    });

    public PublishedForm? Find(Guid workspaceId, Guid versionId)
    {
        var found = _entries.Get<PublishedForm>((workspaceId, versionId));
        Requests.Add(1, new KeyValuePair<string, object?>("result", found is null ? "miss" : "hit"));
        return found;
    }

    public void Add(Guid workspaceId, PublishedForm form) =>
        _entries.Set((workspaceId, form.VersionId), form, new MemoryCacheEntryOptions { Size = 1 });

    public void Dispose() => _entries.Dispose();
}

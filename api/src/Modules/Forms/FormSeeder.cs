using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms;

/// <summary>
/// Publishes the shared sections and the forms of <c>contracts</c>. It adds missing versions and never changes one.
/// After an admin has published a version, the form or section belongs to the clinic and gets no more seeds.
/// </summary>
internal sealed class FormSeeder(FormsDbContext database, Guid workspaceId)
{
    /// <summary>With the workspace, a number that no other lock in this database uses.</summary>
    private const long LockId = 7_301_944_120_551;

    private readonly List<(SectionPin Pin, SectionVersion Version)> _sections = [];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two instances can start a release at the same time. The second one waits, and then finds all versions.
        await database.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({workspaceId.ToString()}, {LockId}))", cancellationToken);
        foreach (var seeds in Read("sections").GroupBy(seed => seed.Slug))
        {
            await SeedSectionAsync(seeds.Key, [.. seeds], cancellationToken);
        }
        foreach (var seeds in Read("forms").GroupBy(seed => seed.Slug))
        {
            await SeedFormAsync(seeds.Key, [.. seeds], cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task SeedSectionAsync(string slug, List<Seed> seeds, CancellationToken cancellationToken)
    {
        var section = await database.Sections.SingleOrDefaultAsync(
            candidate => candidate.WorkspaceId == workspaceId && candidate.Slug == slug, cancellationToken);
        if (section is null)
        {
            section = new Section { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Slug = slug };
            database.Sections.Add(section);
        }
        var published = await database.SectionVersions.Where(version => version.SectionId == section.Id)
            .ToDictionaryAsync(version => version.Number, cancellationToken);
        var isSeeded = published.Values.All(version => version.PublishedBy is null);
        foreach (var seed in seeds)
        {
            var content = seed.Content.Deserialize<DraftContent>(FormJson.Options)!;
            var result = FormComposer.ComposeSection(content.Title, content.Item);
            var definition = result.Definition ?? throw NotValid(seed, result.Errors);
            if (published.TryGetValue(seed.Number, out var version))
            {
                if (version.PublishedBy is not null)
                {
                    continue;
                }
                if (version.Title != content.Title || !AreEqual(version.Item, FormComposer.ItemsOf(definition.Item[0])))
                {
                    throw Changed(seed);
                }
            }
            else if (isSeeded)
            {
                version = new SectionVersion
                {
                    Id = Guid.CreateVersion7(),
                    SectionId = section.Id,
                    Number = seed.Number,
                    Title = content.Title,
                    Item = FormComposer.ItemsOf(definition.Item[0]),
                    PublishedAt = DateTimeOffset.UtcNow,
                };
                database.SectionVersions.Add(version);
            }
            else
            {
                continue;
            }
            _sections.Add((new SectionPin(slug, seed.Number), version));
        }
        if (_sections.LastOrDefault(known => known.Pin.Slug == slug).Version is { } latest
            && !await database.SectionDrafts.AnyAsync(draft => draft.OwnerId == section.Id, cancellationToken))
        {
            database.SectionDrafts.Add(new SectionDraft
            {
                OwnerId = section.Id,
                WorkspaceId = workspaceId,
                Title = latest.Title,
                Item = latest.Item,
            });
        }
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedFormAsync(string slug, List<Seed> seeds, CancellationToken cancellationToken)
    {
        var form = await database.Forms.SingleOrDefaultAsync(
            candidate => candidate.WorkspaceId == workspaceId && candidate.Slug == slug, cancellationToken);
        if (form is null)
        {
            form = new Form { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Slug = slug };
            database.Forms.Add(form);
            await database.SaveChangesAsync(cancellationToken);
        }
        var published = await database.Versions.Where(version => version.FormId == form.Id)
            .ToDictionaryAsync(version => version.Number, cancellationToken);
        var isSeeded = published.Values.All(version => version.PublishedBy is null);
        // An admin can make an older version active, and a release must not take that back.
        var followsSeeds = form.ActiveVersionId is null
            || published.Values.MaxBy(version => version.Number)?.Id == form.ActiveVersionId;
        (string Title, string Item)? latest = null;
        (string Title, string Item)? previous = null;
        foreach (var seed in seeds)
        {
            var result = FormDefinitionReader.Read(Encoding.UTF8.GetBytes(seed.Content.ToJsonString()));
            var definition = result.Definition ?? throw NotValid(seed, result.Errors);
            // From the model, so that a change in formatting is not a change in content.
            var hash = FormComposer.HashOf(definition);
            if (published.TryGetValue(seed.Number, out var version))
            {
                if (version.PublishedBy is not null)
                {
                    continue;
                }
                if (!version.ContentHash.AsSpan().SequenceEqual(hash))
                {
                    throw Changed(seed);
                }
                await UseSharedSectionsAsync(version, definition, cancellationToken);
            }
            else if (isSeeded)
            {
                version = new FormVersion
                {
                    Id = Guid.CreateVersion7(),
                    FormId = form.Id,
                    Number = seed.Number,
                    Definition = Encoding.UTF8.GetString(FormComposer.ToJson(definition)),
                    ContentHash = hash,
                    SourceItem = "[]",
                    PublishedAt = DateTimeOffset.UtcNow,
                };
                // Complete before the first save, because the application role cannot change a published version.
                await UseSharedSectionsAsync(version, definition, cancellationToken);
                database.Versions.Add(version);
                await database.SaveChangesAsync(cancellationToken);
                form.ActiveVersionId = followsSeeds ? version.Id : form.ActiveVersionId;
            }
            else
            {
                continue;
            }
            latest = (definition.Title, version.SourceItem);
            if (published.ContainsKey(seed.Number))
            {
                previous = latest;
            }
        }
        if (latest is { } content)
        {
            var draft = await database.FormDrafts.SingleOrDefaultAsync(
                candidate => candidate.OwnerId == form.Id, cancellationToken);
            if (draft is null)
            {
                database.FormDrafts.Add(new FormDraft
                {
                    OwnerId = form.Id,
                    WorkspaceId = workspaceId,
                    Title = content.Title,
                    Item = content.Item,
                });
            }
            else if (latest != previous && previous is { } old
                && draft.Title == old.Title && AreEqual(draft.Item, old.Item))
            {
                // Nobody edited it. The old content would take the new version back at the next publication.
                draft.Title = content.Title;
                draft.Item = content.Item;
                draft.Revision++;
            }
        }
        await database.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The seeded forms are complete, so that every client can read them alone. This finds the shared sections in them.
    /// A form from a release without shared sections gets its references here too.
    /// </summary>
    private async Task UseSharedSectionsAsync(
        FormVersion version, FormDefinition definition, CancellationToken cancellationToken)
    {
        if (await database.FormVersionSections.AnyAsync(link => link.FormVersionId == version.Id, cancellationToken))
        {
            return;
        }
        var source = new JsonArray();
        foreach (var item in definition.Item)
        {
            var shared = _sections.LastOrDefault(known =>
                known.Version.Title == item.Text && AreEqual(known.Version.Item, FormComposer.ItemsOf(item)));
            if (shared.Version is null || item.EnableWhen is not null || item.Extension is not null)
            {
                source.Add(JsonSerializer.SerializeToNode(item, FormJson.Options));
                continue;
            }
            source.Add(SharedSections.CreateReference(item.LinkId, shared.Pin));
            database.FormVersionSections.Add(
                new FormVersionSection { FormVersionId = version.Id, SectionVersionId = shared.Version.Id });
        }
        version.SourceItem = source.ToJsonString();
    }

    private static bool AreEqual(string json, string other) =>
        JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(other));

    private static InvalidOperationException NotValid(Seed seed, IReadOnlyList<DefinitionError> errors) =>
        new($"The seed {seed.Name} is not valid: {errors[0]}");

    private static InvalidOperationException Changed(Seed seed) =>
        new($"{seed.Name}.json changed after its publication. Add a new version instead.");

    private sealed record Seed(string Name, string Slug, int Number, JsonNode Content);

    /// <summary>The files <c>folder/slug/number.json</c>, in the order of their numbers.</summary>
    private static List<Seed> Read(string folder)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var seeds = new List<Seed>();
        foreach (var name in assembly.GetManifestResourceNames().Select(name => name.Replace('\\', '/')))
        {
            if (name.Split('/') is [var root, var slug, var number] && root == folder)
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                seeds.Add(new Seed(
                    name, slug, int.Parse(number, CultureInfo.InvariantCulture), JsonNode.Parse(stream)!));
            }
        }
        return [.. seeds.OrderBy(seed => seed.Number)];
    }
}

/// <summary>The seeded sections and forms for the workspace of a visitor.</summary>
internal sealed class WorkspaceForms(FormsDbContext database) : IWorkspaceSeed
{
    public Task SeedAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        new FormSeeder(database, workspaceId).SeedAsync(cancellationToken);
}

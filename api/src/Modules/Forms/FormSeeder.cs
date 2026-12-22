using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms;

/// <summary>Publishes the forms of <c>contracts/forms</c>. It adds missing versions and never changes one.</summary>
internal static class FormSeeder
{
    /// <summary>Any number that no other lock in this database uses.</summary>
    private const long LockId = 7_301_944_120_551;

    public static async Task SeedAsync(FormsDbContext database, Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two instances can start a release at the same time. The second one waits, and then finds all versions.
        await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockId})", cancellationToken);
        foreach (var seeds in ReadSeeds().GroupBy(seed => seed.Slug))
        {
            var form = await database.Forms.SingleOrDefaultAsync(
                candidate => candidate.WorkspaceId == workspaceId && candidate.Slug == seeds.Key, cancellationToken);
            if (form is null)
            {
                form = new Form { Id = Guid.CreateVersion7(), WorkspaceId = workspaceId, Slug = seeds.Key };
                database.Forms.Add(form);
                await database.SaveChangesAsync(cancellationToken);
            }

            var published = await database.Versions
                .Where(version => version.FormId == form.Id)
                .ToDictionaryAsync(version => version.Number, version => version.ContentHash, cancellationToken);
            foreach (var seed in seeds.OrderBy(seed => seed.Number))
            {
                var hash = SHA256.HashData(seed.Definition);
                if (published.TryGetValue(seed.Number, out var known))
                {
                    if (!known.AsSpan().SequenceEqual(hash))
                    {
                        throw new InvalidOperationException(
                            $"{seed.Slug}/{seed.Number}.json changed after its publication. Add a new version instead.");
                    }
                    continue;
                }
                var version = new FormVersion
                {
                    Id = Guid.CreateVersion7(),
                    FormId = form.Id,
                    Number = seed.Number,
                    Definition = System.Text.Encoding.UTF8.GetString(seed.Definition),
                    ContentHash = hash,
                    PublishedAt = DateTimeOffset.UtcNow,
                };
                database.Versions.Add(version);
                await database.SaveChangesAsync(cancellationToken);
                form.ActiveVersionId = version.Id;
            }
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static IEnumerable<(string Slug, int Number, byte[] Definition)> ReadSeeds()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var content = new MemoryStream();
            stream.CopyTo(content);
            var result = FormDefinitionReader.Read(content.ToArray());
            var definition = result.Definition
                ?? throw new InvalidOperationException($"The seeded form {name} is not valid: {result.Errors[0]}");

            // From the model, so that a change in formatting is not a change in content.
            var parts = name.Split('/', '\\');
            yield return (
                parts[0],
                int.Parse(definition.Version, System.Globalization.CultureInfo.InvariantCulture),
                JsonSerializer.SerializeToUtf8Bytes(definition, FormJson.Options));
        }
    }
}

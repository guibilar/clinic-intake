using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Integrations.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ClinicIntake.Modules.Integrations;

/// <summary>The results of the medication search in the memory of this instance.</summary>
internal sealed class LookupMemory : IDisposable
{
    public MemoryCache Entries { get; } = new(new MemoryCacheOptions { SizeLimit = 5000 });

    public void Dispose() => Entries.Dispose();
}

/// <summary>
/// The medication search for a patient. It always answers: without a result in time, the patient types the name as
/// text. The search text is patient input, so it never goes into a log, a trace, or a metric.
/// </summary>
internal sealed partial class MedicationLookup(
    IMedicationSearch search,
    ServiceTargets targets,
    LookupMemory memory,
    IntegrationsDbContext database,
    ICurrentWorkspace workspace,
    TimeProvider time)
{
    public const int MaxQueryLength = 80;
    private const int MinQueryLength = 3;
    private const int MaxExpiredRows = 100;

    /// <summary>The provider recommends 12 to 24 hours.</summary>
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(24);

    public static async Task<Results<Ok<LookupResults>, ProblemHttpResult>> SearchAsync(
        string q, MedicationLookup lookup, CancellationToken cancellationToken)
    {
        var query = Spaces().Replace(q, " ").Trim().ToLowerInvariant();
        return query.Length is < MinQueryLength or > MaxQueryLength || query.Any(char.IsControl)
            ? Problems.Of(StatusCodes.Status400BadRequest, "malformed_request")
            : TypedResults.Ok(await lookup.FindAsync(query, cancellationToken));
    }

    private async Task<LookupResults> FindAsync(string query, CancellationToken cancellationToken)
    {
        var target = await targets.FindAsync(ServiceNames.MedicationSearch, workspace.Id, cancellationToken);
        if (target is null)
        {
            IntegrationTelemetry.LookedUp("not_configured", isSimulated: false);
            return LookupResults.Unavailable;
        }
        // An admin who tests a failure must see it. The cache is for all workspaces, so a test must not fill it either.
        var usesCache = !target.IsDisturbed;
        if (usesCache && await FindCachedAsync(query, cancellationToken) is { } cached)
        {
            IntegrationTelemetry.LookedUp(null, isSimulated: false);
            return new LookupResults(true, cached);
        }
        var matches = await search.SearchAsync(query, target, cancellationToken);
        IntegrationTelemetry.LookedUp(matches.Reason, target.IsDisturbed);
        if (matches.Results is not { } results)
        {
            return LookupResults.Unavailable;
        }
        if (usesCache)
        {
            await CacheAsync(query, results, cancellationToken);
        }
        return new LookupResults(true, results);
    }

    private async Task<IReadOnlyList<LookupResult>?> FindCachedAsync(string query, CancellationToken cancellationToken)
    {
        if (memory.Entries.TryGetValue(query, out IReadOnlyList<LookupResult>? known))
        {
            return known;
        }
        var now = time.GetUtcNow();
        var row = await database.CachedLookups.AsNoTracking().SingleOrDefaultAsync(
            lookup => lookup.Source == LookupSource.Medications && lookup.Query == query && lookup.ExpiresAt > now,
            cancellationToken);
        if (row is null)
        {
            return null;
        }
        var results = JsonSerializer.Deserialize<List<LookupResult>>(row.Results, FormJson.Options)!;
        Remember(query, results, row.ExpiresAt - now);
        return results;
    }

    private async Task CacheAsync(
        string query, IReadOnlyList<LookupResult> results, CancellationToken cancellationToken)
    {
        Remember(query, results, CacheTime);
        if (results.Count == 0)
        {
            // Text that finds nothing is perhaps not a medication, but something private. It is not stored.
            return;
        }
        var now = time.GetUtcNow();
        var json = JsonSerializer.Serialize(results, FormJson.Options);
        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO integrations.lookup_cache (source, query, results, expires_at)
            VALUES ({LookupSource.Medications}, {query}, {json}::jsonb, {now + CacheTime})
            ON CONFLICT (source, query) DO UPDATE SET results = excluded.results, expires_at = excluded.expires_at
            """,
            cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""
            WITH expired AS MATERIALIZED (
                SELECT source, query FROM integrations.lookup_cache WHERE expires_at <= {now}
                LIMIT {MaxExpiredRows} FOR UPDATE SKIP LOCKED)
            DELETE FROM integrations.lookup_cache WHERE (source, query) IN (SELECT source, query FROM expired)
            """,
            cancellationToken);
    }

    private void Remember(string query, IReadOnlyList<LookupResult> results, TimeSpan duration) =>
        memory.Entries.Set(query, results, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = duration,
        });

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <param name="Available">False when the search does not work now. The patient types the name as text.</param>
/// <param name="Results">The best match first.</param>
public sealed record LookupResults(bool Available, IReadOnlyList<LookupResult> Results)
{
    internal static LookupResults Unavailable { get; } = new(false, []);
}

/// <summary>A coded result. As an answer, it is a FHIR coding with the same fields.</summary>
public sealed record LookupResult(string System, string Code, string Display);

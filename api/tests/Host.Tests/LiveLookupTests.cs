using System.Net.Http.Json;
using ClinicIntake.Modules.Integrations;
using Microsoft.AspNetCore.Hosting;

namespace ClinicIntake.Host.Tests;

/// <summary>
/// Calls the real service, to notice when its format changes. It runs only when somebody asks for it:
/// <c>LIVE_LOOKUP=1 dotnet test</c>. A few requests, far below the limit of the provider.
/// </summary>
public sealed class LiveLookupTests(DatabaseFixture database)
{
    [Fact]
    public async Task The_real_service_still_has_the_format_that_we_read()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("LIVE_LOOKUP") is not null, "Set LIVE_LOOKUP to run it.");
        await using var api = new ApiFactory(database.AppConnectionString, configure: builder =>
            builder.UseSetting("Integrations:MedicationSearchUrl", "https://rxnav.nlm.nih.gov/REST/"));

        var single = await SearchAsync(api, "metformin");
        var dose = await SearchAsync(api, "metformin 500");
        var nothing = await SearchAsync(api, "qqqzzzxxx");

        Assert.Equal(("6809", "metformin"), (single[0].Code, single[0].Display));
        Assert.Contains(dose, result => result.Display.Contains("500 MG", StringComparison.Ordinal));
        Assert.Equal(single.Count, single.Select(result => result.Code).Distinct().Count());
        Assert.Empty(nothing);
    }

    private static async Task<IReadOnlyList<LookupResult>> SearchAsync(ApiFactory api, string query)
    {
        var found = await api.CreateClient().GetFromJsonAsync<LookupResults>(
            $"/api/lookups/medications?q={query}", TestContext.Current.CancellationToken);
        Assert.True(found!.Available);
        return found.Results;
    }
}

using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace ClinicIntake.Host.Tests;

public sealed class ApiDescriptionTests(DatabaseFixture database)
{
    /// <summary>To write the file: <c>UPDATE_CONTRACTS=1 dotnet test</c>. Then generate the web types.</summary>
    [Fact]
    public async Task The_committed_api_description_is_current()
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        await using var scope = api.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        var current = (await document.SerializeAsJsonAsync(
            OpenApiSpecVersion.OpenApi3_1, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") + "\n";

        var file = Path.Combine(Path.GetDirectoryName(ThisFile())!, "../../../contracts/openapi.json");
        if (Environment.GetEnvironmentVariable("UPDATE_CONTRACTS") is not null)
        {
            await File.WriteAllTextAsync(file, current, TestContext.Current.CancellationToken);
        }
        Assert.Equal(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken), current);
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}

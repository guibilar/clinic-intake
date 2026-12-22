using ClinicIntake.Host.Tests;
using ClinicIntake.Modules.Access;
using DotNet.Testcontainers.Builders;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(DatabaseFixture))]

namespace ClinicIntake.Host.Tests;

/// <summary>One real PostgreSQL for all tests, with the same roles as the deployed system.</summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private const string AppPassword = "test-app";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("clinic")
        .WithUsername("clinic_owner")
        .WithEnvironment("APP_PASSWORD", AppPassword)
        .WithResourceMapping(FilePath.Of("01-roles.sh"), DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
        .Build();

    public string AppConnectionString =>
        $"Host={_container.Hostname};Port={_container.GetMappedPublicPort(5432)};Database=clinic;" +
        $"Username=clinic_app;Password={AppPassword}";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await AccessModule.MigrateAsync(_container.GetConnectionString(), CancellationToken.None);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

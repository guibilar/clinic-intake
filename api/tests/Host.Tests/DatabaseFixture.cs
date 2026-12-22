using ClinicIntake.Host.Tests;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake;
using DotNet.Testcontainers.Builders;
using Npgsql;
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

    private string OwnerConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await MigrateAsync();
    }

    public async Task MigrateAsync()
    {
        await AccessModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await FormsModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await IntakeModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
    }

    /// <summary>Runs SQL as the owner, to prepare or read what the API does not show.</summary>
    public async Task<object?> SqlAsync(string sql)
    {
        await using var source = NpgsqlDataSource.Create(OwnerConnectionString);
        await using var command = source.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

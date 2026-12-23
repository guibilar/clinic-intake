using ClinicIntake.Host.Tests;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake;
using ClinicIntake.Modules.Integrations;
using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(DatabaseFixture))]

namespace ClinicIntake.Host.Tests;

/// <summary>One real PostgreSQL for all tests, with the same roles as the deployed system.</summary>
public class DatabaseFixture : IAsyncLifetime
{
    private const string AppPassword = "test-app";
    private const string CleanupPassword = "test-cleanup";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("clinic")
        .WithUsername("clinic_owner")
        .WithEnvironment("APP_PASSWORD", AppPassword)
        .WithEnvironment("CLEANUP_PASSWORD", CleanupPassword)
        .WithResourceMapping(FilePath.Of("01-roles.sh"), DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
        .Build();

    public string AppConnectionString => ConnectionStringOf("clinic_app", AppPassword);
    public string CleanupConnectionString => ConnectionStringOf("clinic_cleanup", CleanupPassword);

    private string ConnectionStringOf(string role, string password) =>
        $"Host={_container.Hostname};Port={_container.GetMappedPublicPort(5432)};Database=clinic;" +
        $"Username={role};Password={password}";

    private string OwnerConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await MigrateAsync();
    }

    public async Task MigrateAsync()
    {
        await AccessModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await AuditModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await FormsModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await FormsModule.SeedAsync(OwnerConnectionString, AccessModule.SeededWorkspaceId, CancellationToken.None);
        await IntakeModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
        await IntegrationsModule.MigrateAsync(OwnerConnectionString, CancellationToken.None);
    }

    public const string StaffPassword = "test-staff";

    /// <summary>A new clinic with the seeded staff and forms, so that a test can publish without an effect on others.</summary>
    public async Task<Guid> CreateWorkspaceAsync()
    {
        var id = Guid.CreateVersion7();
        await SqlAsync($"INSERT INTO access.workspace (id, name, created_at) VALUES ('{id}', 'Test clinic', now())");
        await SeedStaffAsync(id, StaffPassword);
        await SeedFormsAsync(id);
        return id;
    }

    public Task SeedStaffAsync(Guid workspaceId, string password) =>
        AccessModule.SeedStaffAsync(OwnerConnectionString, workspaceId, password, CancellationToken.None);

    public Task SeedFormsAsync(Guid workspaceId) =>
        FormsModule.SeedAsync(OwnerConnectionString, workspaceId, CancellationToken.None);

    /// <summary>Runs SQL as the owner, to prepare or read what the API does not show.</summary>
    public async Task<object?> SqlAsync(string sql)
    {
        await using var source = NpgsqlDataSource.Create(OwnerConnectionString);
        await using var command = source.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

/// <summary>The newest version of each form in <c>contracts/forms</c>.</summary>
internal static class SeededForms
{
    public const int Cardiology = 5;
    public const int Dermatology = 4;
}

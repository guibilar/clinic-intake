using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ClinicIntake.Modules.Access.Persistence;

internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options) : DbContext(options)
{
    private const string Schema = "access";

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("migrations", Schema))
            // These failures also throw, and the host logs each exception once.
            .ConfigureWarnings(warnings => warnings.Log(
                (RelationalEventId.ConnectionError, LogLevel.Debug),
                (RelationalEventId.CommandError, LogLevel.Debug),
                (CoreEventId.QueryIterationFailed, LogLevel.Debug),
                (CoreEventId.SaveChangesFailed, LogLevel.Debug)));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Workspace>(workspace =>
        {
            workspace.ToTable("workspace");
            workspace.HasKey(entity => entity.Id).HasName("pk_workspace");
            workspace.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            workspace.Property(entity => entity.Name).HasColumnName("name").HasMaxLength(Workspace.MaxNameLength);
            workspace.Property(entity => entity.CreatedAt).HasColumnName("created_at");
            workspace.HasData(new Workspace
            {
                Id = Workspace.SeededId,
                Name = "Harbor Clinic",
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            });
        });
    }
}

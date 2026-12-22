using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Audit.Persistence;

internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    private const string Schema = "audit";

    public DbSet<AuditEntry> Entries => Set<AuditEntry>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseModuleDatabase(connectionString, Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.ToTable("audit_entry");
            entry.HasKey(entity => entity.Id).HasName("pk_audit_entry");
            entry.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            entry.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            entry.Property(entity => entity.OccurredAt).HasColumnName("occurred_at");
            entry.Property(entity => entity.Action).HasColumnName("action").HasMaxLength(AuditEntry.MaxActionLength);
            entry.Property(entity => entity.StaffId).HasColumnName("staff_id");
            entry.Property(entity => entity.StaffName).HasColumnName("staff_name")
                .HasMaxLength(AuditEntry.MaxNameLength);
            entry.Property(entity => entity.TargetId).HasColumnName("target_id");
            entry.Property(entity => entity.Slug).HasColumnName("slug").HasMaxLength(AuditEntry.MaxNameLength);
            entry.Property(entity => entity.Version).HasColumnName("version");
            entry.Property(entity => entity.TraceId).HasColumnName("trace_id").HasMaxLength(AuditEntry.TraceIdLength);
            entry.HasIndex(entity => new { entity.WorkspaceId, entity.OccurredAt, entity.Id })
                .HasDatabaseName("ix_audit_entry_workspace_time");
        });
    }
}

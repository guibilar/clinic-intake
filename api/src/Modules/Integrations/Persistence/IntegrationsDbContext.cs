using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Integrations.Persistence;

internal sealed class IntegrationsDbContext(DbContextOptions<IntegrationsDbContext> options) : DbContext(options)
{
    private const string Schema = "integrations";

    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<CachedLookup> CachedLookups => Set<CachedLookup>();
    public DbSet<SimulatorMode> SimulatorModes => Set<SimulatorMode>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseModuleDatabase(connectionString, Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Delivery>(delivery =>
        {
            delivery.ToTable("delivery");
            delivery.HasKey(entity => entity.Id).HasName("pk_delivery");
            delivery.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            delivery.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            delivery.Property(entity => entity.ResponseId).HasColumnName("response_id");
            delivery.Property(entity => entity.Slug).HasColumnName("slug").HasMaxLength(Delivery.MaxSlugLength);
            delivery.Property(entity => entity.Version).HasColumnName("version");
            delivery.Property(entity => entity.Status).HasColumnName("status").HasMaxLength(Delivery.MaxStatusLength);
            delivery.Property(entity => entity.Attempts).HasColumnName("attempts");
            delivery.Property(entity => entity.NextAttemptAt).HasColumnName("next_attempt_at");
            delivery.Property(entity => entity.LeaseId).HasColumnName("lease_id");
            delivery.Property(entity => entity.LastErrorCode).HasColumnName("last_error_code")
                .HasMaxLength(Delivery.MaxErrorCodeLength);
            delivery.Property(entity => entity.ExternalId).HasColumnName("external_id")
                .HasMaxLength(Delivery.MaxExternalIdLength);
            delivery.Property(entity => entity.CreatedAt).HasColumnName("created_at");
            delivery.Property(entity => entity.DeliveredAt).HasColumnName("delivered_at");
            delivery.Property(entity => entity.TraceParent).HasColumnName("trace_parent")
                .HasMaxLength(Delivery.TraceParentLength);
            delivery.HasIndex(entity => entity.ResponseId).IsUnique().HasDatabaseName("ux_delivery_response");
            delivery.HasIndex(entity => new { entity.WorkspaceId, entity.CreatedAt, entity.Id })
                .HasDatabaseName("ix_delivery_workspace_time");
            // Almost all rows are delivered, so these two stay small.
            delivery.HasIndex(entity => entity.NextAttemptAt).HasDatabaseName("ix_delivery_due")
                .HasFilter("status IN ('pending', 'sending')");
            delivery.HasIndex(entity => new { entity.WorkspaceId, entity.Status }).HasDatabaseName("ix_delivery_open")
                .HasFilter("status <> 'delivered'");
        });
        modelBuilder.Entity<CachedLookup>(lookup =>
        {
            lookup.ToTable("lookup_cache");
            lookup.HasKey(entity => new { entity.Source, entity.Query }).HasName("pk_lookup_cache");
            lookup.Property(entity => entity.Source).HasColumnName("source").HasMaxLength(CachedLookup.MaxSourceLength);
            lookup.Property(entity => entity.Query).HasColumnName("query").HasMaxLength(MedicationLookup.MaxQueryLength);
            lookup.Property(entity => entity.Results).HasColumnName("results").HasColumnType("jsonb");
            lookup.Property(entity => entity.ExpiresAt).HasColumnName("expires_at");
            lookup.HasIndex(entity => entity.ExpiresAt).HasDatabaseName("ix_lookup_cache_expiry");
        });
        modelBuilder.Entity<SimulatorMode>(mode =>
        {
            mode.ToTable("simulator_mode");
            mode.HasKey(entity => new { entity.WorkspaceId, entity.Service }).HasName("pk_simulator_mode");
            mode.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            mode.Property(entity => entity.Service).HasColumnName("service").HasMaxLength(40);
            mode.Property(entity => entity.Mode).HasColumnName("mode").HasMaxLength(20);
        });
    }
}

using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Access.Persistence;

internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options) : DbContext(options)
{
    private const string Schema = "access";

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<StaffMember> Staff => Set<StaffMember>();
    public DbSet<StaffSession> StaffSessions => Set<StaffSession>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseModuleDatabase(connectionString, Schema);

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
            workspace.Property(entity => entity.ExpiresAt).HasColumnName("expires_at");
            workspace.Property(entity => entity.TokenHash).HasColumnName("token_hash");
            workspace.HasIndex(entity => entity.TokenHash).IsUnique().HasDatabaseName("ux_workspace_token");
            workspace.HasIndex(entity => entity.ExpiresAt).HasDatabaseName("ix_workspace_expiry");
            workspace.HasData(new Workspace
            {
                Id = Workspace.SeededId,
                Name = Workspace.DefaultName,
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            });
        });
        modelBuilder.Entity<StaffMember>(staff =>
        {
            staff.ToTable("staff");
            staff.HasKey(entity => entity.Id).HasName("pk_staff");
            staff.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            staff.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            staff.Property(entity => entity.Email).HasColumnName("email").HasMaxLength(StaffMember.MaxEmailLength);
            staff.Property(entity => entity.Name).HasColumnName("name").HasMaxLength(StaffMember.MaxNameLength);
            staff.Property(entity => entity.Role).HasColumnName("role").HasMaxLength(20);
            staff.Property(entity => entity.PasswordHash).HasColumnName("password_hash").HasMaxLength(200);
            staff.HasIndex(entity => new { entity.WorkspaceId, entity.Email })
                .IsUnique().HasDatabaseName("ux_staff_workspace_email");
            staff.HasOne<Workspace>().WithMany().HasForeignKey(entity => entity.WorkspaceId)
                .HasConstraintName("fk_staff_workspace").OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StaffSession>(session =>
        {
            session.ToTable("staff_session");
            session.HasKey(entity => entity.TokenHash).HasName("pk_staff_session");
            session.Property(entity => entity.TokenHash).HasColumnName("token_hash");
            session.Property(entity => entity.StaffId).HasColumnName("staff_id");
            session.Property(entity => entity.ExpiresAt).HasColumnName("expires_at");
            session.HasIndex(entity => entity.StaffId).HasDatabaseName("ix_staff_session_staff");
            session.HasOne<StaffMember>().WithMany().HasForeignKey(entity => entity.StaffId)
                .HasConstraintName("fk_staff_session_staff").OnDelete(DeleteBehavior.Cascade);
        });
    }
}

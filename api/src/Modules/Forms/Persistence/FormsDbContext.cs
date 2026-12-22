using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms.Persistence;

internal sealed class FormsDbContext(DbContextOptions<FormsDbContext> options) : DbContext(options)
{
    private const string Schema = "forms";

    public DbSet<Form> Forms => Set<Form>();
    public DbSet<FormVersion> Versions => Set<FormVersion>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseModuleDatabase(connectionString, Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Form>(form =>
        {
            form.ToTable("form");
            form.HasKey(entity => entity.Id).HasName("pk_form");
            form.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            form.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            form.Property(entity => entity.Slug).HasColumnName("slug").HasMaxLength(Form.MaxSlugLength);
            form.Property(entity => entity.ActiveVersionId).HasColumnName("active_version_id");
            form.HasIndex(entity => new { entity.WorkspaceId, entity.Slug })
                .IsUnique().HasDatabaseName("ux_form_workspace_slug");
            form.HasIndex(entity => entity.ActiveVersionId).HasDatabaseName("ix_form_active_version");
            form.HasOne<FormVersion>().WithMany().HasForeignKey(entity => entity.ActiveVersionId)
                .HasConstraintName("fk_form_active_version").OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FormVersion>(version =>
        {
            version.ToTable("form_version");
            version.HasKey(entity => entity.Id).HasName("pk_form_version");
            version.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            version.Property(entity => entity.FormId).HasColumnName("form_id");
            version.Property(entity => entity.Number).HasColumnName("number");
            version.Property(entity => entity.Definition).HasColumnName("definition").HasColumnType("jsonb");
            version.Property(entity => entity.ContentHash).HasColumnName("content_hash");
            version.Property(entity => entity.PublishedAt).HasColumnName("published_at");
            version.HasIndex(entity => new { entity.FormId, entity.Number })
                .IsUnique().HasDatabaseName("ux_form_version_form_number");
            version.HasOne<Form>().WithMany().HasForeignKey(entity => entity.FormId)
                .HasConstraintName("fk_form_version_form").OnDelete(DeleteBehavior.Restrict);
        });
    }
}

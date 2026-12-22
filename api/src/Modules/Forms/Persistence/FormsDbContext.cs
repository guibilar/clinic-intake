using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Forms.Persistence;

internal sealed class FormsDbContext(DbContextOptions<FormsDbContext> options) : DbContext(options)
{
    private const string Schema = "forms";
    private const int MaxNameLength = 100;

    public DbSet<Form> Forms => Set<Form>();
    public DbSet<FormVersion> Versions => Set<FormVersion>();
    public DbSet<FormDraft> FormDrafts => Set<FormDraft>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<SectionDraft> SectionDrafts => Set<SectionDraft>();
    public DbSet<SectionVersion> SectionVersions => Set<SectionVersion>();
    public DbSet<FormVersionSection> FormVersionSections => Set<FormVersionSection>();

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
            version.Property(entity => entity.SourceItem).HasColumnName("source_item").HasColumnType("jsonb");
            version.Property(entity => entity.PublishedAt).HasColumnName("published_at");
            version.Property(entity => entity.PublishedBy).HasColumnName("published_by").HasMaxLength(MaxNameLength);
            version.HasIndex(entity => new { entity.FormId, entity.Number })
                .IsUnique().HasDatabaseName("ux_form_version_form_number");
            version.HasOne<Form>().WithMany().HasForeignKey(entity => entity.FormId)
                .HasConstraintName("fk_form_version_form").OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Section>(section =>
        {
            section.ToTable("section");
            section.HasKey(entity => entity.Id).HasName("pk_section");
            section.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            section.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            section.Property(entity => entity.Slug).HasColumnName("slug").HasMaxLength(Form.MaxSlugLength);
            section.HasIndex(entity => new { entity.WorkspaceId, entity.Slug })
                .IsUnique().HasDatabaseName("ux_section_workspace_slug");
        });
        modelBuilder.Entity<SectionVersion>(version =>
        {
            version.ToTable("section_version");
            version.HasKey(entity => entity.Id).HasName("pk_section_version");
            version.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            version.Property(entity => entity.SectionId).HasColumnName("section_id");
            version.Property(entity => entity.Number).HasColumnName("number");
            version.Property(entity => entity.Title).HasColumnName("title").HasMaxLength(Draft.MaxTitleLength);
            version.Property(entity => entity.Item).HasColumnName("item").HasColumnType("jsonb");
            version.Property(entity => entity.PublishedAt).HasColumnName("published_at");
            version.Property(entity => entity.PublishedBy).HasColumnName("published_by").HasMaxLength(MaxNameLength);
            version.HasIndex(entity => new { entity.SectionId, entity.Number })
                .IsUnique().HasDatabaseName("ux_section_version_section_number");
            version.HasOne<Section>().WithMany().HasForeignKey(entity => entity.SectionId)
                .HasConstraintName("fk_section_version_section").OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FormVersionSection>(link =>
        {
            link.ToTable("form_version_section");
            link.HasKey(entity => new { entity.FormVersionId, entity.SectionVersionId })
                .HasName("pk_form_version_section");
            link.Property(entity => entity.FormVersionId).HasColumnName("form_version_id");
            link.Property(entity => entity.SectionVersionId).HasColumnName("section_version_id");
            link.HasIndex(entity => entity.SectionVersionId).HasDatabaseName("ix_form_version_section_section_version");
            link.HasOne<FormVersion>().WithMany().HasForeignKey(entity => entity.FormVersionId)
                .HasConstraintName("fk_form_version_section_form_version").OnDelete(DeleteBehavior.Restrict);
            link.HasOne<SectionVersion>().WithMany().HasForeignKey(entity => entity.SectionVersionId)
                .HasConstraintName("fk_form_version_section_section_version").OnDelete(DeleteBehavior.Restrict);
        });
        ConfigureDraft<FormDraft, Form>(modelBuilder, "form_draft", "form_id");
        ConfigureDraft<SectionDraft, Section>(modelBuilder, "section_draft", "section_id");
    }

    private static void ConfigureDraft<TDraft, TOwner>(ModelBuilder modelBuilder, string table, string ownerColumn)
        where TDraft : Draft
        where TOwner : class =>
        modelBuilder.Entity<TDraft>(draft =>
        {
            draft.ToTable(table);
            draft.HasKey(entity => entity.OwnerId).HasName($"pk_{table}");
            draft.Property(entity => entity.OwnerId).HasColumnName(ownerColumn).ValueGeneratedNever();
            draft.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            draft.Property(entity => entity.Title).HasColumnName("title").HasMaxLength(Draft.MaxTitleLength);
            draft.Property(entity => entity.Item).HasColumnName("item").HasColumnType("jsonb");
            draft.Property(entity => entity.Revision).HasColumnName("revision").IsConcurrencyToken();
            draft.HasOne<TOwner>().WithOne().HasForeignKey<TDraft>(entity => entity.OwnerId)
                .HasConstraintName($"fk_{table}_owner").OnDelete(DeleteBehavior.Cascade);
        });
}

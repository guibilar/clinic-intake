using ClinicIntake.Modules.Access;
using Microsoft.EntityFrameworkCore;

namespace ClinicIntake.Modules.Intake.Persistence;

internal sealed class IntakeDbContext(DbContextOptions<IntakeDbContext> options) : DbContext(options)
{
    private const string Schema = "intake";

    public DbSet<Response> Responses => Set<Response>();
    public DbSet<PatientSession> Sessions => Set<PatientSession>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseModuleDatabase(connectionString, Schema);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Response>(response =>
        {
            response.ToTable("response");
            response.HasKey(entity => entity.Id).HasName("pk_response");
            response.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
            response.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            response.Property(entity => entity.FormVersionId).HasColumnName("form_version_id");
            response.Property(entity => entity.Answers).HasColumnName("answers").HasColumnType("jsonb");
            response.Property(entity => entity.Revision).HasColumnName("revision").IsConcurrencyToken();
            response.Property(entity => entity.StartedAt).HasColumnName("started_at");
            response.Property(entity => entity.SubmittedAt).HasColumnName("submitted_at");
            response.Property(entity => entity.ReviewedAt).HasColumnName("reviewed_at");
            response.Property(entity => entity.ReviewedBy).HasColumnName("reviewed_by").HasMaxLength(100);
            // For the list of a clinician. A draft is not in it.
            response.HasIndex(entity => new { entity.WorkspaceId, entity.SubmittedAt, entity.Id })
                .HasFilter("submitted_at IS NOT NULL").HasDatabaseName("ix_response_workspace_submitted");
        });
        modelBuilder.Entity<ResponseFlag>(flag =>
        {
            flag.ToTable("flag");
            flag.HasKey(entity => new { entity.ResponseId, entity.Position }).HasName("pk_flag");
            flag.Property(entity => entity.ResponseId).HasColumnName("response_id");
            flag.Property(entity => entity.Position).HasColumnName("position").ValueGeneratedNever();
            flag.Property(entity => entity.LinkId).HasColumnName("link_id")
                .HasMaxLength(ResponseFlag.MaxLinkIdLength);
            flag.Property(entity => entity.Severity).HasColumnName("severity")
                .HasMaxLength(ResponseFlag.MaxSeverityLength);
            flag.Property(entity => entity.Message).HasColumnName("message");
            flag.HasOne<Response>().WithMany(response => response.Flags).HasForeignKey(entity => entity.ResponseId)
                .HasConstraintName("fk_flag_response").OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PatientSession>(session =>
        {
            session.ToTable("patient_session");
            session.HasKey(entity => entity.TokenHash).HasName("pk_patient_session");
            session.Property(entity => entity.TokenHash).HasColumnName("token_hash");
            session.Property(entity => entity.WorkspaceId).HasColumnName("workspace_id");
            session.Property(entity => entity.ResponseId).HasColumnName("response_id");
            session.Property(entity => entity.ExpiresAt).HasColumnName("expires_at");
            session.HasIndex(entity => entity.ResponseId).HasDatabaseName("ix_patient_session_response");
            session.HasOne<Response>().WithMany().HasForeignKey(entity => entity.ResponseId)
                .HasConstraintName("fk_patient_session_response").OnDelete(DeleteBehavior.Cascade);
        });
    }
}

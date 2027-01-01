using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает таблицу состояния, рабочие аренды и зашифрованное содержимое.
/// </summary>
internal sealed class WorkflowJobConfiguration : IEntityTypeConfiguration<WorkflowJobRow>
{
    /// <summary>
    /// Определяет ограничения данных и индексы чтения состояния и очереди.
    /// </summary>
    /// <param name="builder">Построитель таблицы задания.</param>
    public void Configure(EntityTypeBuilder<WorkflowJobRow> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(
            "workflow_jobs",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_workflow_jobs_owner",
                    "owner_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_stage",
                    "stage BETWEEN 1 AND 12");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_progress",
                    "progress BETWEEN 0 AND 100");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_version",
                    "version >= 1");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_dates",
                    "updated_at >= created_at");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_payload",
                    "octet_length(protected_payload) BETWEEN 1 AND 67109888");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_error",
                    "error_code ~ '^[a-z0-9._-]{1,80}$'");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_lease",
                    "(stage IN (2, 5, 8)) = (lease_until IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_lease_id",
                    "(stage IN (2, 5, 8)) = (lease_id IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_marker_id",
                    "next_marker_id >= 1");
                table.HasCheckConstraint(
                    "ck_workflow_jobs_marker_bytes",
                    "marker_bytes BETWEEN 0 AND 8589934592");
            });

        builder.HasKey(job => job.Id);
        builder.Property(job => job.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(job => job.OwnerId)
            .HasColumnName("owner_id");

        builder.Property(job => job.Stage)
            .HasColumnName("stage");

        builder.Property(job => job.Progress)
            .HasColumnName("progress");

        builder.Property(job => job.Version)
            .HasColumnName("version")
            .IsConcurrencyToken();

        builder.Property(job => job.CreatedAt)
            .HasColumnName("created_at");

        builder.Property(job => job.UpdatedAt)
            .HasColumnName("updated_at");

        builder.Property(job => job.LeaseUntil)
            .HasColumnName("lease_until");

        builder.Property(job => job.LeaseId)
            .HasColumnName("lease_id");

        builder.Property(job => job.NextMarkerId)
            .HasColumnName("next_marker_id")
            .HasDefaultValue(1L);

        builder.Property(job => job.MarkerBytes)
            .HasColumnName("marker_bytes")
            .HasDefaultValue(0L);

        builder.Property(job => job.ProtectedPayload)
            .HasColumnName("protected_payload")
            .IsRequired();

        builder.Property(job => job.ErrorCode)
            .HasColumnName("error_code")
            .HasMaxLength(80);

        builder.HasIndex(job => new { job.OwnerId, job.UpdatedAt, job.Id })
            .HasDatabaseName("ix_workflow_jobs_owner_updated")
            .IsDescending(false, true, false);

        builder.HasIndex(job => new { job.UpdatedAt, job.Id })
            .HasDatabaseName("ix_workflow_jobs_claim")
            .HasFilter("stage IN (1, 2, 4, 5, 7, 8)");
    }
}

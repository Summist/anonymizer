using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

/// <summary>
/// Настраивает защищённый каталог со стабильными номерами и уникальным закрытым индексом.
/// </summary>
internal sealed class WorkflowMarkerConfiguration : IEntityTypeConfiguration<WorkflowMarkerRow>
{
    /// <summary>
    /// Определяет ключ, ограничения шифртекста и индекс точного совпадения.
    /// </summary>
    public void Configure(EntityTypeBuilder<WorkflowMarkerRow> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(
            "workflow_markers",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_workflow_markers_id",
                    "id > 0");
                table.HasCheckConstraint(
                    "ck_workflow_markers_blind_index",
                    "octet_length(blind_index) = 32");
                table.HasCheckConstraint(
                    "ck_workflow_markers_payload",
                    "octet_length(protected_payload) BETWEEN 1 AND 4195328");
            });

        builder.HasKey(row => new { row.JobId, row.Id });

        builder.Property(row => row.JobId)
            .HasColumnName("job_id");
        builder.Property(row => row.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(row => row.BlindIndex)
            .HasColumnName("blind_index")
            .IsRequired();
        builder.Property(row => row.ProtectedPayload)
            .HasColumnName("protected_payload")
            .IsRequired();

        builder.HasIndex(row => new { row.JobId, row.BlindIndex })
            .HasDatabaseName("ux_workflow_markers_blind_index")
            .IsUnique();

        builder.HasOne<WorkflowJobRow>()
            .WithMany()
            .HasForeignKey(row => row.JobId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

/// <summary>
/// Определяет ключевую последовательность пакетов и ограничения каждого шифртекста.
/// </summary>
internal sealed class WorkflowBatchConfiguration : IEntityTypeConfiguration<WorkflowBatchRow>
{
    /// <summary>
    /// Настраивает составной ключ для чтения страницы без пропуска предыдущих строк.
    /// </summary>
    public void Configure(EntityTypeBuilder<WorkflowBatchRow> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(
            "workflow_batches",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_workflow_batches_kind",
                    "kind BETWEEN 1 AND 5");
                table.HasCheckConstraint(
                    "ck_workflow_batches_range",
                    "start_index >= 0 AND item_count BETWEEN 1 AND 65536 AND start_index <= 9223372036854775807 - item_count");
                table.HasCheckConstraint(
                    "ck_workflow_batches_payload",
                    "octet_length(protected_payload) BETWEEN 1 AND 4195328");
            });

        builder.HasKey(row => new { row.JobId, row.BatchSetId, row.Kind, row.StartIndex });

        builder.Property(row => row.JobId)
            .HasColumnName("job_id");
        builder.Property(row => row.BatchSetId)
            .HasColumnName("batch_set_id");
        builder.Property(row => row.Kind)
            .HasColumnName("kind");
        builder.Property(row => row.StartIndex)
            .HasColumnName("start_index");
        builder.Property(row => row.ItemCount)
            .HasColumnName("item_count");
        builder.Property(row => row.ProtectedPayload)
            .HasColumnName("protected_payload")
            .IsRequired();

        builder.HasOne<WorkflowBatchSetRow>()
            .WithMany()
            .HasForeignKey(row => new { row.JobId, row.BatchSetId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

/// <summary>
/// Определяет поколение пакетов и каскадную очистку после удаления задания.
/// </summary>
internal sealed class WorkflowBatchSetConfiguration : IEntityTypeConfiguration<WorkflowBatchSetRow>
{
    /// <summary>
    /// Настраивает ключ поколения, объём и связь с приватным заданием.
    /// </summary>
    public void Configure(EntityTypeBuilder<WorkflowBatchSetRow> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(
            "workflow_batch_sets",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_workflow_batch_sets_bytes",
                    "stored_bytes BETWEEN 0 AND 8589934592");
            });

        builder.HasKey(row => new { row.JobId, row.Id });
        builder.Property(row => row.JobId)
            .HasColumnName("job_id");
        builder.Property(row => row.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(row => row.IsPublished)
            .HasColumnName("is_published");
        builder.Property(row => row.StoredBytes)
            .HasColumnName("stored_bytes");
        builder.Property(row => row.CreatedAt)
            .HasColumnName("created_at");

        builder.HasOne<WorkflowJobRow>()
            .WithMany()
            .HasForeignKey(row => row.JobId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

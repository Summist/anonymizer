using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

/// <summary>
/// Определяет принадлежность записи каталога опубликованному или рабочему поколению.
/// </summary>
internal sealed class WorkflowMarkerMembershipConfiguration : IEntityTypeConfiguration<WorkflowMarkerMembershipRow>
{
    /// <summary>
    /// Настраивает уникальную связь маркера и поколения без дублирования шифртекста.
    /// </summary>
    public void Configure(EntityTypeBuilder<WorkflowMarkerMembershipRow> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("workflow_marker_memberships");

        builder.HasKey(row => new { row.JobId, row.BatchSetId, row.MarkerId });

        builder.Property(row => row.JobId)
            .HasColumnName("job_id");
        builder.Property(row => row.BatchSetId)
            .HasColumnName("batch_set_id");
        builder.Property(row => row.MarkerId)
            .HasColumnName("marker_id");

        builder.HasOne<WorkflowBatchSetRow>()
            .WithMany()
            .HasForeignKey(row => new { row.JobId, row.BatchSetId })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<WorkflowMarkerRow>()
            .WithMany()
            .HasForeignKey(row => new { row.JobId, Id = row.MarkerId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

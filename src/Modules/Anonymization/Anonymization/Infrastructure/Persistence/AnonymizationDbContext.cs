using Anonymizer.Anonymization.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Хранит приватные задания модуля Anonymization.
/// </summary>
public sealed class AnonymizationDbContext : DbContext
{
    internal const string Schema = "anonymization";

    /// <summary>
    /// Создаёт контекст хранилища заданий с переданными параметрами EF Core.
    /// </summary>
    /// <param name="options">Параметры подключения PostgreSQL.</param>
    public AnonymizationDbContext(DbContextOptions<AnonymizationDbContext> options)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    internal DbSet<WorkflowJobRow> Jobs => Set<WorkflowJobRow>();

    internal DbSet<WorkflowBatchSetRow> BatchSets => Set<WorkflowBatchSetRow>();

    internal DbSet<WorkflowBatchRow> Batches => Set<WorkflowBatchRow>();

    internal DbSet<WorkflowReviewBatchRow> ReviewBatches => Set<WorkflowReviewBatchRow>();

    internal DbSet<WorkflowMarkerRow> Markers => Set<WorkflowMarkerRow>();

    internal DbSet<WorkflowMarkerMembershipRow> MarkerMemberships => Set<WorkflowMarkerMembershipRow>();

    /// <summary>
    /// Настраивает таблицу заданий и ограничения хранилища.
    /// </summary>
    /// <param name="modelBuilder">Построитель модели EF Core.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDbFunction(() => GetServerTime())
            .HasName("clock_timestamp")
            .IsBuiltIn();

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new WorkflowJobConfiguration());
        modelBuilder.ApplyConfiguration(new WorkflowBatchSetConfiguration());
        modelBuilder.ApplyConfiguration(new WorkflowBatchConfiguration());
        modelBuilder.ApplyConfiguration(new WorkflowReviewBatchConfiguration());
        modelBuilder.ApplyConfiguration(new WorkflowMarkerConfiguration());
        modelBuilder.ApplyConfiguration(new WorkflowMarkerMembershipConfiguration());
    }

    /// <summary>
    /// Представляет текущее серверное время в выражениях EF Core.
    /// </summary>
    internal static DateTimeOffset GetServerTime()
    {
        throw new InvalidOperationException("Серверное время доступно только внутри запроса EF Core.");
    }
}

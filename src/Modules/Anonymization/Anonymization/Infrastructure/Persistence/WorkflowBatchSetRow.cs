namespace Anonymizer.Anonymization.Infrastructure.Persistence;

/// <summary>
/// Представляет рабочее поколение пакетов, опубликованное атомарно с итогом задания.
/// </summary>
internal sealed class WorkflowBatchSetRow
{
    internal Guid JobId { get; set; }

    internal Guid Id { get; set; }

    internal bool IsPublished { get; set; }

    internal long StoredBytes { get; set; }

    internal DateTimeOffset CreatedAt { get; set; }
}

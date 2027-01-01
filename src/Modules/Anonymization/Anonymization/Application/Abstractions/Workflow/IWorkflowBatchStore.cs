using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит ограниченные зашифрованные пакеты рабочего поколения задания.
/// </summary>
public interface IWorkflowBatchStore
{
    /// <summary>
    /// Дописывает непрерывный пакет только к действующей рабочей аренде.
    /// </summary>
    Task<Result<Unit, OperationError>> AppendAsync(
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        WorkflowBatchKind kind,
        long startIndex,
        int itemCount,
        byte[] payload,
        CancellationToken cancellationToken);

    /// <summary>
    /// Возвращает ограниченную страницу опубликованных пакетов по курсору; -1 означает начало.
    /// </summary>
    Task<Result<WorkflowBatchPage, OperationError>> ReadPageAsync(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches,
        CancellationToken cancellationToken);

    /// <summary>
    /// Находит опубликованный пакет, содержащий сквозную позицию элемента.
    /// </summary>
    Task<WorkflowBatch?> ReadContainingAsync(
        Guid ownerId,
        Guid jobId,
        Guid batchSetId,
        WorkflowBatchKind kind,
        long itemIndex,
        CancellationToken cancellationToken);

    /// <summary>
    /// Читает пока неопубликованные пакеты только текущей действующей аренды.
    /// </summary>
    Task<Result<WorkflowBatchPage, OperationError>> ReadStagedPageAsync(
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        WorkflowBatchKind kind,
        long afterStartIndex,
        int maxBatches,
        CancellationToken cancellationToken);

    /// <summary>
    /// Сохраняет зашифрованный выбор для одного опубликованного пакета находок по версии задания.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        long expectedVersion,
        Guid analysisSetId,
        long startIndex,
        int itemCount,
        byte[] payload,
        CancellationToken cancellationToken);

    /// <summary>
    /// Атомарно сохраняет выбор и обновлённый зашифрованный манифест по версии задания.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> SaveReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        long expectedVersion,
        Guid analysisSetId,
        long startIndex,
        int itemCount,
        byte[] payload,
        byte[]? updatedPayload,
        CancellationToken cancellationToken);

    /// <summary>
    /// Читает сохранённый выбор для опубликованного пакета находок.
    /// </summary>
    Task<WorkflowBatch?> ReadReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        Guid analysisSetId,
        long startIndex,
        CancellationToken cancellationToken);
}

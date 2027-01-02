namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Оповещает владельца о сохранённом состоянии.
/// </summary>
public interface IWorkflowProgressPublisher
{
    /// <summary>
    /// Публикует только безопасные метаданные.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="summary">Безопасная сохранённая сводка задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Задача публикации сохранённого состояния.</returns>
    Task PublishAsync(Guid ownerId, WorkflowJobSummary summary, CancellationToken token);
}

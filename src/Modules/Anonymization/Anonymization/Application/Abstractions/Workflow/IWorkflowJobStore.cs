using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит приватные задания, выдаёт рабочие аренды и применяет изменения по версии.
/// </summary>
public interface IWorkflowJobStore
{
    /// <summary>
    /// Создаёт задание анализа владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца.</param>
    /// <param name="payload">Внутреннее содержимое задания.</param>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Сохранённое задание или безопасный отказ ограничения.</returns>
    Task<Result<WorkflowJob, OperationError>> CreateAsync(
        Guid ownerId,
        byte[] payload,
        CancellationToken token);

    /// <summary>
    /// Создаёт задание с заранее выделенным идентификатором либо возвращает сохранённый снимок владельца.
    /// </summary>
    Task<Result<WorkflowJob, OperationError>> CreateAsync(
        Guid ownerId,
        Guid id,
        byte[] payload,
        CancellationToken token);

    /// <summary>
    /// Получает снимок только при совпадении владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Снимок или null для отсутствующего либо чужого задания.</returns>
    Task<WorkflowJob?> GetAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token);

    /// <summary>
    /// Читает безопасные метаданные заданий владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца.</param>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Список заданий без содержимого.</returns>
    Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
        Guid ownerId,
        CancellationToken token);

    /// <summary>
    /// Атомарно арендует следующее ожидающее или просроченное задание.
    /// </summary>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Рабочий снимок или null при отсутствии доступных заданий.</returns>
    Task<WorkflowJob?> ClaimAsync(CancellationToken token);

    /// <summary>
    /// Обновляет только актуальную версию и продлевает рабочую аренду.
    /// </summary>
    /// <param name="job">Ожидаемый снимок.</param>
    /// <param name="stage">Следующий этап.</param>
    /// <param name="progress">Прогресс этапа.</param>
    /// <param name="payload">Новое содержимое; тот же неизменённый буфер снимка означает обновление только метаданных.</param>
    /// <param name="errorCode">Безопасный код ошибки или null.</param>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Новый снимок или ожидаемый отказ после конкурентного изменения, потери аренды или превышения лимита.</returns>
    Task<Result<WorkflowJob, OperationError>> TryUpdateAsync(
        WorkflowJob job,
        WorkflowStage stage,
        int progress,
        byte[] payload,
        string? errorCode,
        CancellationToken token);

    /// <summary>
    /// Удаляет завершённое задание владельца или задание, ожидающее ревью.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца.</param>
    /// <param name="id">Идентификатор задания.</param>
    /// <param name="token">Токен отмены.</param>
    /// <returns>Истина, если задание удалено; ложь для активного, отсутствующего или чужого задания.</returns>
    Task<bool> DeleteAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token);
}

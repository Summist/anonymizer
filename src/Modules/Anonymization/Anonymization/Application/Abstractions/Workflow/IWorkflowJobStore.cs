using System.Text.Json.Serialization;

using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит приватные задания, выдаёт рабочие аренды и применяет изменения по версии.
/// </summary>
/// <remarks>
/// Порт определяет границы хранения рабочего сценария: владелец, версия и аренда проверяются при обращении к данным.
/// Содержимое задания — внутреннее представление, а для пользовательских списков используется сводка без исходных данных.
/// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="id">Заранее выделенный идентификатор нового задания.</param>
    /// <param name="payload">Внутреннее содержимое задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Созданное или ранее сохранённое задание владельца либо безопасный отказ.</returns>
    /// <remarks>
    /// Повтор с тем же идентификатором позволяет завершить привязку передачи без создания второго задания.
    /// Идентификатор другого владельца не даёт доступа к его снимку.
    /// </remarks>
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
    /// <remarks>
    /// Выдача аренды атомарна; полученный снимок используется для рабочих операций с проверкой её актуальности.
    /// </remarks>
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
    /// <remarks>
    /// Версия защищает от потерянных обновлений; рабочая аренда — от записи устаревшим исполнителем.
    /// Ссылка на прежний неизменённый буфер позволяет обновить только метаданные, не переписывая полезную нагрузку.
    /// </remarks>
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

/// <summary>
/// Снимок приватного задания для обработки и оптимистичного обновления.
/// </summary>
/// <param name="Id">Идентификатор задания.</param>
/// <param name="OwnerId">Идентификатор владельца.</param>
/// <param name="Stage">Текущий этап.</param>
/// <param name="Progress">Прогресс текущего этапа от нуля до ста.</param>
/// <param name="Version">Версия снимка.</param>
/// <param name="CreatedAt">Время создания UTC.</param>
/// <param name="UpdatedAt">Время последнего изменения UTC.</param>
/// <param name="Payload">Внутреннее содержимое для авторизованной операции.</param>
/// <param name="ErrorCode">Безопасный машинный код ошибки.</param>
/// <param name="LeaseId">Идентификатор рабочего поколения, стабильный при продлении аренды.</param>
/// <remarks>
/// Снимок используется внутри сценариев обработки и не должен передаваться как публичная сводка, поскольку содержит полезную нагрузку.
/// </remarks>
public sealed record WorkflowJob(
    Guid Id,
    Guid OwnerId,
    WorkflowStage Stage,
    int Progress,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    byte[] Payload,
    string? ErrorCode,
    Guid? LeaseId = null)
{
    /// <summary>
    /// Возвращает название типа, не раскрывая содержимое или идентификаторы.
    /// </summary>
    /// <returns>Название типа.</returns>
    public override string ToString()
    {
        return nameof(WorkflowJob);
    }
}

/// <summary>
/// Безопасные метаданные приватного задания без содержимого документа.
/// </summary>
/// <param name="Id">Идентификатор задания.</param>
/// <param name="Stage">Текущий этап.</param>
/// <param name="Progress">Прогресс текущего этапа от нуля до ста.</param>
/// <param name="Version">Версия снимка.</param>
/// <param name="CreatedAt">Время создания UTC.</param>
/// <param name="UpdatedAt">Время последнего изменения UTC.</param>
/// <param name="ErrorCode">Безопасный машинный код ошибки.</param>
/// <param name="Metrics">Последние измеренные счётчики рабочей фазы, если доступны.</param>
/// <remarks>
/// Сводка предназначена для отображения состояния, в том числе через события прогресса; исходное содержимое и владелец не включаются.
/// </remarks>
public sealed record WorkflowJobSummary(
    Guid Id,
    WorkflowStage Stage,
    int Progress,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ErrorCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkflowProgressMetrics? Metrics = null);

/// <summary>
/// Измеренная работа текущей фазы; неизвестный общий объём не подменяется оценкой.
/// </summary>
/// <param name="Phase">Название текущей фазы работы.</param>
/// <param name="Processed">Фактически обработанное количество единиц этой фазы.</param>
/// <param name="Total">Известное общее количество единиц либо <see langword="null"/>, если объём ещё неизвестен.</param>
/// <remarks>
/// Счётчики относятся к текущей фазе, а не обязательно к целому заданию; неизвестный общий объём не заменяется приблизительным значением.
/// </remarks>
public sealed record WorkflowProgressMetrics(
    string Phase,
    long Processed,
    long? Total);

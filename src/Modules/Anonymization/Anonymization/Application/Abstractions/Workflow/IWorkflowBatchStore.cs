using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит ограниченные зашифрованные пакеты рабочего поколения задания.
/// </summary>
/// <remarks>
/// Пакеты привязаны к владельцу, заданию и поколению; опубликованные и рабочие наборы читаются разными операциями.
/// Содержимое принимается и возвращается как внутреннее представление, а защита при сохранении относится к Infrastructure.
/// </remarks>
public interface IWorkflowBatchStore
{
    /// <summary>
    /// Дописывает непрерывный пакет только к действующей рабочей аренде.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="leaseId">Идентификатор действующей рабочей аренды (рабочего поколения).</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <param name="startIndex">Сквозная позиция первого элемента; должна продолжать предшествующий пакет или быть равна нулю.</param>
    /// <param name="itemCount">Количество элементов пакета.</param>
    /// <param name="payload">Внутреннее содержимое одного пакета до защиты при сохранении.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Подтверждение записи либо безопасный отказ порядка, размера или рабочей аренды.</returns>
    /// <remarks>
    /// Запись не изменяет версию задания; утратившая силу аренда не допускает фиксацию пакета.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="batchSetId">Идентификатор опубликованного поколения.</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <param name="afterStartIndex">Исключительный курсор по начальной позиции пакета; -1 означает чтение с начала.</param>
    /// <param name="maxBatches">Максимальное количество пакетов одной страницы.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Страница пакетов и следующий курсор либо безопасный отказ проверки входа или принадлежности.</returns>
    /// <remarks>
    /// Каждый последующий вызов использует курсор предыдущей страницы; предыдущие пакеты не материализуются повторно.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="batchSetId">Идентификатор опубликованного поколения.</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <param name="itemIndex">Сквозная позиция искомого элемента.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Пакет, содержащий позицию, либо <see langword="null"/>, если доступного пакета нет.</returns>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="leaseId">Идентификатор действующей рабочей аренды (рабочего поколения).</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <param name="afterStartIndex">Исключительный курсор по начальной позиции пакета; -1 означает чтение с начала.</param>
    /// <param name="maxBatches">Максимальное количество пакетов одной страницы.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Страница рабочего поколения и следующий курсор либо безопасный отказ проверки входа или актуальности аренды.</returns>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="expectedVersion">Ожидаемая версия задания для конкурентного контроля.</param>
    /// <param name="analysisSetId">Идентификатор опубликованного поколения анализа.</param>
    /// <param name="startIndex">Начальная позиция соответствующего пакета находок.</param>
    /// <param name="itemCount">Количество находок исходного пакета.</param>
    /// <param name="payload">Внутреннее представление выбора пользователя до защиты при сохранении.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Обновлённые метаданные задания с новой версией либо безопасный отказ.</returns>
    /// <remarks>
    /// Выбор должен соответствовать ровно одному опубликованному пакету находок.
    /// Сохранение допускается на этапе ревью либо повторного ревью.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="expectedVersion">Ожидаемая версия задания для конкурентного контроля.</param>
    /// <param name="analysisSetId">Идентификатор опубликованного поколения анализа.</param>
    /// <param name="startIndex">Начальная позиция соответствующего пакета находок.</param>
    /// <param name="itemCount">Количество находок исходного пакета.</param>
    /// <param name="payload">Внутреннее представление выбора пользователя до защиты при сохранении.</param>
    /// <param name="updatedPayload">Обновлённое содержимое манифеста до защиты; при <see langword="null"/> текущий манифест сохраняется.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Обновлённые метаданные задания с новой версией либо безопасный отказ.</returns>
    /// <remarks>
    /// Выбор и изменение версии с обновлением манифеста, если оно задано, фиксируются в одной транзакции.
    /// При конкурентном конфликте ни одно изменение не должно публиковаться.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="analysisSetId">Идентификатор опубликованного поколения анализа.</param>
    /// <param name="startIndex">Начальная позиция соответствующего пакета находок.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Сохранённый выбор либо <see langword="null"/>, если доступной записи нет.</returns>
    Task<WorkflowBatch?> ReadReviewBatchAsync(
        Guid ownerId,
        Guid jobId,
        Guid analysisSetId,
        long startIndex,
        CancellationToken cancellationToken);
}

/// <summary>
/// Хранит непрерывный пакет элементов без раскрытия содержимого в диагностике.
/// </summary>
/// <param name="StartIndex">Начальная сквозная позиция первого элемента.</param>
/// <param name="ItemCount">Количество элементов пакета.</param>
/// <param name="Payload">Внутреннее расшифрованное представление пакета.</param>
public sealed record WorkflowBatch(
    long StartIndex,
    int ItemCount,
    byte[] Payload)
{
    /// <summary>
    /// Возвращает безопасное имя типа без содержимого.
    /// </summary>
    /// <returns>Имя типа без содержимого пакета.</returns>
    public override string ToString()
    {
        return nameof(WorkflowBatch);
    }
}

/// <summary>
/// Представляет ограниченную страницу пакетов и курсор следующего чтения.
/// </summary>
/// <param name="Batches">Пакеты в исходном порядке.</param>
/// <param name="NextCursor">Начальная позиция последнего возвращённого пакета либо null в конце.</param>
public sealed record WorkflowBatchPage(
    IReadOnlyList<WorkflowBatch> Batches,
    long? NextCursor)
{
    /// <summary>
    /// Возвращает безопасное имя типа без содержимого пакетов.
    /// </summary>
    /// <returns>Имя типа без содержимого страницы.</returns>
    public override string ToString()
    {
        return nameof(WorkflowBatchPage);
    }
}

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Предоставляет ограниченные страницы ревью, серверный выбор и потоковый выходной файл.
/// </summary>
public interface IWorkflowReviewService
{
    /// <summary>
    /// Читает метаданные задания без загрузки исходного документа и полного набора находок.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Метаданные задания либо ожидаемый отказ.</returns>
    Task<Result<WorkflowJobMetadata, OperationError>> GetMetadataAsync(
        Guid ownerId,
        Guid jobId,
        CancellationToken token);

    /// <summary>
    /// Возвращает ограниченную страницу кандидатов для текущей ревизии.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="filter">Фильтр и курсор страницы кандидатов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Страница кандидатов либо ожидаемый отказ.</returns>
    Task<Result<WorkflowReviewPage, OperationError>> GetFindingsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewFilter filter,
        CancellationToken token);

    /// <summary>
    /// Возвращает ограниченную страницу индексов и длин текстовых сегментов.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="query">Параметры страницы метаданных сегментов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Страница сегментов либо ожидаемый отказ.</returns>
    Task<Result<WorkflowReviewSegmentPage, OperationError>> GetSegmentsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSegmentQuery query,
        CancellationToken token);

    /// <summary>
    /// Читает ограниченный неизменный диапазон текста выбранного сегмента.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="query">Сегмент, координаты и ревизия текстового окна.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Ограниченное окно текста либо ожидаемый отказ.</returns>
    Task<Result<WorkflowReviewText, OperationError>> GetTextAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewTextQuery query,
        CancellationToken token);

    /// <summary>
    /// Применяет изменение отдельной находки, правило категории или общий режим выбора для всей ревизии.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="command">Идемпотентная команда изменения ревью.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сохранённое состояние ревью либо ожидаемый отказ.</returns>
    Task<Result<WorkflowReviewState, OperationError>> ApplySelectionAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSelectionCommand command,
        CancellationToken token);

    /// <summary>
    /// Создаёт проверенную ручную находку в текущей ревизии и сохраняет её выбор.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="command">Идемпотентная команда создания ручного кандидата.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сохранённый кандидат и состояние ревью либо ожидаемый отказ.</returns>
    Task<Result<WorkflowManualReviewResult, OperationError>> AddManualAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowManualRangeCommand command,
        CancellationToken token);

    /// <summary>
    /// Ставит экспорт в очередь, фиксируя точную сохранённую версию серверного выбора.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="request">Версии задания, ревизии и выбора для фиксации.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка поставленного в очередь задания либо ожидаемый отказ.</returns>
    Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowLargeExportRequest request,
        CancellationToken token);

    /// <summary>
    /// Открывает принадлежащий владельцу неизменяемый артефакт с ограниченной потоковой расшифровкой. Возвращённый поток должен поддерживать Seek/Length; HTTP-слой освобождает его по завершении передачи.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="kind">Назначение скачиваемого артефакта.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Потоковый результат скачивания либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Поток поддерживает Seek и Length; вызывающий HTTP-слой освобождает его по завершении передачи.
    /// </remarks>
    Task<Result<WorkflowArtifactDownload, OperationError>> OpenDownloadAsync(
        Guid ownerId,
        Guid jobId,
        string kind,
        CancellationToken token);
}

/// <summary>
/// Метаданные задания и его текущей ревизии без исходного текста и полного набора кандидатов.
/// </summary>
/// <param name="Summary">Безопасная сводка задания.</param>
/// <param name="FileName">Имя документа.</param>
/// <param name="HasExport">Признак завершённого экспорта.</param>
/// <param name="HasRestore">Признак завершённого восстановления.</param>
/// <param name="CanRestore">Признак доступности восстановления.</param>
/// <param name="RestoreCount">Число завершённых восстановлений.</param>
/// <param name="SupportsPagedReview">Признак доступности постраничного ревью.</param>
/// <param name="Review">Состояние ревью.</param>
/// <param name="ResidualReviewAddedCount">Число добавленных кандидатов повторного ревью.</param>
/// <param name="ResidualIssuesTruncated">Признак ограничения списка остаточных проблем.</param>
/// <param name="ResidualReviewStartId">Первый идентификатор кандидата повторного ревью либо null.</param>
public sealed record WorkflowJobMetadata(
    WorkflowJobSummary Summary,
    string FileName,
    bool HasExport,
    bool HasRestore,
    bool CanRestore,
    int RestoreCount,
    bool SupportsPagedReview,
    WorkflowReviewState? Review,
    int ResidualReviewAddedCount = 0,
    bool ResidualIssuesTruncated = false,
    long? ResidualReviewStartId = null)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowJobMetadata);
    }
}

/// <summary>
/// Состояние ревью с отдельной ревизией кандидатов, версией выбора и полными счётчиками.
/// </summary>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов.</param>
/// <param name="Version">Ожидаемая версия задания.</param>
/// <param name="CandidateCount">Общее число кандидатов.</param>
/// <param name="SelectedCount">Общее число выбранных кандидатов.</param>
/// <param name="Mode">Глобальный режим выбора.</param>
/// <param name="SegmentCount">Число сегментов документа.</param>
/// <param name="CategorySelections">Политика выбора по категориям либо null.</param>
/// <param name="CategoryCounts">Число кандидатов по категориям либо null.</param>
/// <param name="CategorySelectedCounts">Число выбранных кандидатов по категориям либо null.</param>
public sealed record WorkflowReviewState(
    long Revision,
    long Version,
    long CandidateCount,
    long SelectedCount,
    string Mode,
    long SegmentCount,
    IReadOnlyDictionary<EntityCategory, bool>? CategorySelections = null,
    IReadOnlyDictionary<EntityCategory, long>? CategoryCounts = null,
    IReadOnlyDictionary<EntityCategory, long>? CategorySelectedCounts = null);

/// <summary>
/// Параметры курсорного запроса: cursor — последний полученный id, filter — all, selected или unselected.
/// </summary>
/// <param name="Cursor">Последний полученный стабильный идентификатор кандидата либо null.</param>
/// <param name="Limit">Максимальный размер страницы.</param>
/// <param name="Filter">Режим отбора all, selected или unselected.</param>
/// <param name="SegmentIndex">Ограничение по индексу сегмента либо null.</param>
/// <param name="Category">Ограничение по категории либо null.</param>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов либо null.</param>
public sealed record WorkflowReviewFilter(
    long? Cursor,
    int Limit,
    string Filter,
    long? SegmentIndex,
    EntityCategory? Category,
    long? Revision);

/// <summary>
/// Ограниченный кандидат текущей ревизии с выбранным состоянием и небольшим предпросмотром.
/// </summary>
/// <param name="Id">Стабильный идентификатор объекта.</param>
/// <param name="SegmentIndex">Индекс сегмента в документе.</param>
/// <param name="Start">Начало диапазона в UTF-16 относительно сегмента.</param>
/// <param name="Length">Длина диапазона в UTF-16.</param>
/// <param name="Category">Категория найденных данных.</param>
/// <param name="Selected">Явно заданное состояние выбора.</param>
/// <param name="OverlapsSelected">Признак пересечения с выбранным диапазоном.</param>
/// <param name="Preview">Ограниченное окно текста кандидата.</param>
/// <param name="PreviewStart">Смещение начала окна в UTF-16.</param>
public sealed record WorkflowReviewItem(
    long Id,
    long SegmentIndex,
    long Start,
    int Length,
    EntityCategory Category,
    bool Selected,
    bool OverlapsSelected,
    string Preview,
    long PreviewStart)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowReviewItem);
    }
}

/// <summary>
/// Страница кандидатов, курсор следующей страницы и число результатов применённого фильтра.
/// </summary>
/// <param name="Items">Элементы текущей страницы.</param>
/// <param name="NextCursor">Курсор следующей страницы либо null.</param>
/// <param name="TotalCount">Общее число подходящих элементов.</param>
/// <param name="Review">Состояние ревью.</param>
public sealed record WorkflowReviewPage(
    IReadOnlyList<WorkflowReviewItem> Items,
    long? NextCursor,
    long TotalCount,
    WorkflowReviewState Review)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowReviewPage);
    }
}

/// <summary>
/// Параметры курсорной страницы текстовых сегментов.
/// </summary>
/// <param name="Cursor">Курсор продолжения страницы либо null.</param>
/// <param name="Limit">Максимальный размер страницы.</param>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов либо null.</param>
public sealed record WorkflowReviewSegmentQuery(
    long? Cursor,
    int Limit,
    long? Revision);

/// <summary>
/// Индекс и длина сегмента в координатах UTF-16 без его текста.
/// </summary>
/// <param name="Index">Индекс сегмента.</param>
/// <param name="Length">Длина диапазона в UTF-16.</param>
public sealed record WorkflowReviewSegmentInfo(
    long Index,
    long Length);

/// <summary>
/// Страница метаданных сегментов с курсором и состоянием ревью.
/// </summary>
/// <param name="Items">Элементы текущей страницы.</param>
/// <param name="NextCursor">Курсор следующей страницы либо null.</param>
/// <param name="TotalCount">Общее число подходящих элементов.</param>
/// <param name="Review">Состояние ревью.</param>
public sealed record WorkflowReviewSegmentPage(
    IReadOnlyList<WorkflowReviewSegmentInfo> Items,
    long? NextCursor,
    long TotalCount,
    WorkflowReviewState Review);

/// <summary>
/// Запрос ограниченного текстового окна внутри одного сегмента.
/// </summary>
/// <param name="SegmentIndex">Индекс сегмента в документе.</param>
/// <param name="Start">Начало диапазона в UTF-16 относительно сегмента.</param>
/// <param name="Length">Длина диапазона в UTF-16.</param>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов либо null.</param>
public sealed record WorkflowReviewTextQuery(
    long SegmentIndex,
    long Start,
    int Length,
    long? Revision);

/// <summary>
/// Авторизованное ограниченное окно текста сегмента в координатах UTF-16.
/// </summary>
/// <param name="Index">Индекс сегмента.</param>
/// <param name="Start">Смещение начала окна в UTF-16.</param>
/// <param name="Text">Авторизованное текстовое окно.</param>
/// <param name="TotalLength">Полная длина сегмента в UTF-16.</param>
public sealed record WorkflowReviewText(
    long Index,
    long Start,
    string Text,
    long TotalLength)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowReviewText);
    }
}

/// <summary>
/// Устанавливает состояние одного стабильного идентификатора кандидата.
/// </summary>
/// <param name="Id">Стабильный идентификатор объекта.</param>
/// <param name="Selected">Явно заданное состояние выбора.</param>
public sealed record WorkflowSelectionChange(
    long Id,
    bool Selected);

/// <summary>
/// Идемпотентная команда ревью: общий режим all/none, правило категории либо изменение одной находки.
/// </summary>
/// <param name="RequestId">Идентификатор идемпотентного запроса.</param>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов.</param>
/// <param name="Version">Ожидаемая версия задания.</param>
/// <param name="Mode">Новый глобальный режим all либо none или null.</param>
/// <param name="Changes">Индивидуальные изменения выбора кандидатов.</param>
/// <param name="Category">Категория для изменения политики либо null.</param>
/// <param name="CategorySelected">Новое состояние категории либо null.</param>
public sealed record WorkflowReviewSelectionCommand(
    Guid RequestId,
    long Revision,
    long Version,
    string? Mode = null,
    IReadOnlyList<WorkflowSelectionChange>? Changes = null,
    EntityCategory? Category = null,
    bool? CategorySelected = null);

/// <summary>
/// Идемпотентная команда добавления вручную выбранного диапазона в текущую ревизию.
/// </summary>
/// <param name="RequestId">Идентификатор идемпотентного запроса.</param>
/// <param name="Revision">Ожидаемая ревизия списка кандидатов.</param>
/// <param name="Version">Ожидаемая версия задания.</param>
/// <param name="SegmentIndex">Индекс сегмента в документе.</param>
/// <param name="Start">Начало диапазона в UTF-16 относительно сегмента.</param>
/// <param name="Length">Длина диапазона в UTF-16.</param>
/// <param name="Category">Категория найденных данных.</param>
public sealed record WorkflowManualRangeCommand(
    Guid RequestId,
    long Revision,
    long Version,
    long SegmentIndex,
    long Start,
    int Length,
    EntityCategory Category);

/// <summary>
/// Новое состояние серверного выбора и созданный кандидат ручного ревью.
/// </summary>
/// <param name="Review">Состояние ревью.</param>
/// <param name="Item">Созданный кандидат.</param>
public sealed record WorkflowManualReviewResult(
    WorkflowReviewState Review,
    WorkflowReviewItem Item)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowManualReviewResult);
    }
}

/// <summary>
/// Версии задания, ревизии и серверного выбора, которые экспорт должен зафиксировать атомарно.
/// </summary>
/// <param name="Version">Ожидаемая версия задания.</param>
/// <param name="ReviewRevision">Ожидаемая ревизия ревью.</param>
/// <param name="SelectionVersion">Ожидаемая версия выбора.</param>
public sealed record WorkflowLargeExportRequest(
    long Version,
    long ReviewRevision,
    long SelectionVersion);

/// <summary>
/// Неизменяемый выходной файл с ограниченной потоковой расшифровкой и непрозрачным идентификатором версии. ETag передаётся без кавычек, поток передаётся во владение вызывающей стороны.
/// </summary>
/// <param name="FileName">Безопасное имя скачиваемого файла.</param>
/// <param name="Content">Поток содержимого файла.</param>
/// <param name="Length">Полная длина файла в байтах.</param>
/// <param name="ETag">Непрозрачный идентификатор версии без кавычек.</param>
/// <remarks>
/// ETag передаётся без кавычек, поток передаётся во владение вызывающей стороны.
/// </remarks>
public sealed record WorkflowArtifactDownload(
    string FileName,
    Stream Content,
    long Length,
    string ETag)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowArtifactDownload);
    }
}

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Загружает приватные документы последовательно, небольшими возобновляемыми частями.
/// </summary>
public interface IWorkflowTransferService
{
    /// <summary>
    /// Создаёт незавершённую загрузку владельца с конечным размером и назначением.
    /// </summary>
    Task<Result<WorkflowUploadStatus, OperationError>> BeginAsync(
        Guid ownerId,
        WorkflowUploadStartRequest request,
        CancellationToken token);

    /// <summary>
    /// Возвращает незавершённые и доступные для возобновления загрузки владельца.
    /// </summary>
    Task<IReadOnlyList<WorkflowUploadStatus>> ListAsync(
        Guid ownerId,
        CancellationToken token);

    /// <summary>
    /// Читает подтверждённое смещение и манифест частей только для владельца.
    /// </summary>
    Task<Result<WorkflowUploadStatus, OperationError>> GetAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);

    /// <summary>
    /// Сохраняет одну часть атомарно, проверяя длину, смещение и SHA-256 до подтверждения.
    /// Повтор той же части возвращает уже сохранённое состояние без дублирования.
    /// </summary>
    Task<Result<WorkflowUploadStatus, OperationError>> PutChunkAsync(
        Guid ownerId,
        Guid uploadId,
        long offset,
        long contentLength,
        string sha256,
        Stream content,
        CancellationToken token);

    /// <summary>
    /// Завершает полную загрузку и ставит анализ или восстановление в очередь ровно один раз.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);

    /// <summary>
    /// Удаляет незавершённую загрузку и принадлежащие ей временные части.
    /// </summary>
    Task<Result<bool, OperationError>> AbortAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);
}

/// <summary>
/// Предоставляет ограниченные страницы ревью, серверный выбор и потоковый выходной файл.
/// </summary>
public interface IWorkflowReviewService
{
    /// <summary>
    /// Читает метаданные задания без загрузки исходного документа и полного набора находок.
    /// </summary>
    Task<Result<WorkflowJobMetadata, OperationError>> GetMetadataAsync(
        Guid ownerId,
        Guid jobId,
        CancellationToken token);

    /// <summary>
    /// Возвращает ограниченную страницу кандидатов для текущей ревизии.
    /// </summary>
    Task<Result<WorkflowReviewPage, OperationError>> GetFindingsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewFilter filter,
        CancellationToken token);

    /// <summary>
    /// Возвращает ограниченную страницу индексов и длин текстовых сегментов.
    /// </summary>
    Task<Result<WorkflowReviewSegmentPage, OperationError>> GetSegmentsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSegmentQuery query,
        CancellationToken token);

    /// <summary>
    /// Читает ограниченный неизменный диапазон текста выбранного сегмента.
    /// </summary>
    Task<Result<WorkflowReviewText, OperationError>> GetTextAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewTextQuery query,
        CancellationToken token);

    /// <summary>
    /// Применяет изменение отдельной находки, правило категории или общий режим выбора для всей ревизии.
    /// </summary>
    Task<Result<WorkflowReviewState, OperationError>> ApplySelectionAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSelectionCommand command,
        CancellationToken token);

    /// <summary>
    /// Создаёт проверенную ручную находку в текущей ревизии и сохраняет её выбор.
    /// </summary>
    Task<Result<WorkflowManualReviewResult, OperationError>> AddManualAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowManualRangeCommand command,
        CancellationToken token);

    /// <summary>
    /// Ставит экспорт в очередь, фиксируя точную сохранённую версию серверного выбора.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowLargeExportRequest request,
        CancellationToken token);

    /// <summary>
    /// Открывает принадлежащий владельцу неизменяемый артефакт с ограниченной потоковой расшифровкой.
    /// Возвращённый поток должен поддерживать Seek/Length; HTTP-слой освобождает его по завершении передачи.
    /// </summary>
    Task<Result<WorkflowArtifactDownload, OperationError>> OpenDownloadAsync(
        Guid ownerId,
        Guid jobId,
        string kind,
        CancellationToken token);
}

/// <summary>
/// Описывает будущую загрузку: kind равен analysis или restore, для восстановления нужны jobId и version.
/// </summary>
public sealed record WorkflowUploadStartRequest(
    string FileName,
    long TotalBytes,
    string Kind,
    Guid? JobId = null,
    long? Version = null)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowUploadStartRequest);
    }
}

/// <summary>
/// Подтверждённая часть загружаемого файла; SHA-256 доступен только владельцу для проверки возобновления.
/// </summary>
public sealed record WorkflowUploadChunk(
    long Offset,
    int Length,
    string Sha256)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowUploadChunk);
    }
}

/// <summary>
/// Метаданные возобновляемой загрузки с подтверждённым смещением и манифестом принятых частей.
/// </summary>
public sealed record WorkflowUploadStatus(
    Guid Id,
    string FileName,
    long TotalBytes,
    long Offset,
    int ChunkBytes,
    DateTimeOffset ExpiresAt,
    string Kind,
    Guid? JobId,
    long? TargetVersion,
    bool Completed,
    WorkflowJobSummary? Job,
    IReadOnlyList<WorkflowUploadChunk> Chunks)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowUploadStatus);
    }
}

/// <summary>
/// Метаданные задания и его текущей ревизии без исходного текста и полного набора кандидатов.
/// </summary>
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
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowJobMetadata);
    }
}

/// <summary>
/// Состояние ревью с отдельной ревизией кандидатов, версией выбора и полными счётчиками.
/// </summary>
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
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowReviewItem);
    }
}

/// <summary>
/// Страница кандидатов, курсор следующей страницы и число результатов применённого фильтра.
/// </summary>
public sealed record WorkflowReviewPage(
    IReadOnlyList<WorkflowReviewItem> Items,
    long? NextCursor,
    long TotalCount,
    WorkflowReviewState Review)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowReviewPage);
    }
}

/// <summary>
/// Параметры курсорной страницы текстовых сегментов.
/// </summary>
public sealed record WorkflowReviewSegmentQuery(
    long? Cursor,
    int Limit,
    long? Revision);

/// <summary>
/// Индекс и длина сегмента в координатах UTF-16 без его текста.
/// </summary>
public sealed record WorkflowReviewSegmentInfo(
    long Index,
    long Length);

/// <summary>
/// Страница метаданных сегментов с курсором и состоянием ревью.
/// </summary>
public sealed record WorkflowReviewSegmentPage(
    IReadOnlyList<WorkflowReviewSegmentInfo> Items,
    long? NextCursor,
    long TotalCount,
    WorkflowReviewState Review);

/// <summary>
/// Запрос ограниченного текстового окна внутри одного сегмента.
/// </summary>
public sealed record WorkflowReviewTextQuery(
    long SegmentIndex,
    long Start,
    int Length,
    long? Revision);

/// <summary>
/// Авторизованное ограниченное окно текста сегмента в координатах UTF-16.
/// </summary>
public sealed record WorkflowReviewText(
    long Index,
    long Start,
    string Text,
    long TotalLength)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowReviewText);
    }
}

/// <summary>
/// Устанавливает состояние одного стабильного идентификатора кандидата.
/// </summary>
public sealed record WorkflowSelectionChange(
    long Id,
    bool Selected);

/// <summary>
/// Идемпотентная команда ревью: общий режим all/none, правило категории либо изменение одной находки.
/// </summary>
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
public sealed record WorkflowManualReviewResult(
    WorkflowReviewState Review,
    WorkflowReviewItem Item)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowManualReviewResult);
    }
}

/// <summary>
/// Версии задания, ревизии и серверного выбора, которые экспорт должен зафиксировать атомарно.
/// </summary>
public sealed record WorkflowLargeExportRequest(
    long Version,
    long ReviewRevision,
    long SelectionVersion);

/// <summary>
/// Неизменяемый выходной файл с ограниченной потоковой расшифровкой и непрозрачным идентификатором версии.
/// ETag передаётся без кавычек, поток передаётся во владение вызывающей стороны.
/// </summary>
public sealed record WorkflowArtifactDownload(
    string FileName,
    Stream Content,
    long Length,
    string ETag)
{
    /// <inheritdoc />
    public override string ToString()
    {
        return nameof(WorkflowArtifactDownload);
    }
}

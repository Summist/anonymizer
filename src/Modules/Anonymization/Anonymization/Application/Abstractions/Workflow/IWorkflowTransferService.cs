using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Передаёт разные файлы параллельно, сохраняя порядок блоков каждого документа.
/// </summary>
public interface IWorkflowTransferService
{
    /// <summary>
    /// Создаёт незавершённую загрузку владельца с конечным размером и назначением.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="request">Имя, длина и назначение будущей загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Статус созданной загрузки либо ожидаемый отказ.</returns>
    Task<Result<WorkflowUploadStatus, OperationError>> BeginAsync(
        Guid ownerId,
        WorkflowUploadStartRequest request,
        CancellationToken token);

    /// <summary>
    /// Возвращает незавершённые и доступные для возобновления загрузки владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Состояния доступных владельцу загрузок.</returns>
    Task<IReadOnlyList<WorkflowUploadStatus>> ListAsync(
        Guid ownerId,
        CancellationToken token);

    /// <summary>
    /// Читает подтверждённое смещение и манифест частей только для владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Статус загрузки либо ожидаемый отказ.</returns>
    Task<Result<WorkflowUploadStatus, OperationError>> GetAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);

    /// <summary>
    /// Сохраняет одну часть атомарно, проверяя длину, смещение и SHA-256 до подтверждения. Повтор той же части возвращает уже сохранённое состояние без дублирования.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="offset">Начальное смещение в байтах.</param>
    /// <param name="contentLength">Указанная длина части в байтах.</param>
    /// <param name="sha256">Отпечаток SHA-256 части.</param>
    /// <param name="content">Поток переданных байтов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Подтверждённое состояние загрузки либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Повтор идентичной части не дублирует данные.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка поставленного в очередь задания либо ожидаемый отказ.</returns>
    Task<Result<WorkflowJobSummary, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);

    /// <summary>
    /// Удаляет незавершённую загрузку и принадлежащие ей временные части.
    /// </summary>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="uploadId">Идентификатор загрузки.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Подтверждение удаления либо ожидаемый отказ.</returns>
    Task<Result<bool, OperationError>> AbortAsync(
        Guid ownerId,
        Guid uploadId,
        CancellationToken token);
}

/// <summary>
/// Описывает будущую загрузку: kind равен analysis или restore, для восстановления нужны jobId и version.
/// </summary>
/// <param name="FileName">Имя документа.</param>
/// <param name="TotalBytes">Общая ожидаемая длина файла в байтах.</param>
/// <param name="Kind">Назначение загрузки: analysis или restore.</param>
/// <param name="JobId">Идентификатор задания либо null.</param>
/// <param name="Version">Ожидаемая версия восстанавливаемого задания либо null.</param>
/// <param name="AnalyzeCategories">Категории для поиска в исходном документе.</param>
/// <param name="HideCategories">Начальный выбор скрываемых категорий.</param>
public sealed record WorkflowUploadStartRequest(
    string FileName,
    long TotalBytes,
    string Kind,
    Guid? JobId = null,
    long? Version = null,
    EntityCategory[]? AnalyzeCategories = null,
    EntityCategory[]? HideCategories = null)
{
    /// <summary>
    /// Возвращает настройки анализа, сохраняя отсутствие настроек в прежних запросах.
    /// </summary>
    public WorkflowAnalysisOptions? GetAnalysisOptions()
    {
        // Запрос восстановления не должен создавать собственную область поиска.
        if (AnalyzeCategories is null && HideCategories is null)
        {
            return null;
        }

        return new WorkflowAnalysisOptions(AnalyzeCategories, HideCategories);
    }

    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowUploadStartRequest);
    }
}

/// <summary>
/// Подтверждённая часть загружаемого файла; SHA-256 доступен только владельцу для проверки возобновления.
/// </summary>
/// <param name="Offset">Начальное смещение в байтах.</param>
/// <param name="Length">Длина подтверждённой части в байтах.</param>
/// <param name="Sha256">Отпечаток SHA-256 содержимого.</param>
public sealed record WorkflowUploadChunk(
    long Offset,
    int Length,
    string Sha256)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowUploadChunk);
    }
}

/// <summary>
/// Метаданные возобновляемой загрузки с подтверждённым смещением и манифестом принятых частей.
/// </summary>
/// <param name="Id">Идентификатор загрузки.</param>
/// <param name="FileName">Имя документа.</param>
/// <param name="TotalBytes">Общая ожидаемая длина файла в байтах.</param>
/// <param name="Offset">Подтверждённое смещение следующей части.</param>
/// <param name="ChunkBytes">Максимальный размер части в байтах.</param>
/// <param name="ExpiresAt">Окончание срока доступности загрузки.</param>
/// <param name="Kind">Назначение загрузки: analysis или restore.</param>
/// <param name="JobId">Идентификатор задания либо null.</param>
/// <param name="TargetVersion">Ожидаемая версия целевого задания либо null.</param>
/// <param name="Completed">Признак завершённой загрузки.</param>
/// <param name="Job">Сводка связанного задания либо null.</param>
/// <param name="Chunks">Манифест подтверждённых частей.</param>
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
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString()
    {
        return nameof(WorkflowUploadStatus);
    }
}

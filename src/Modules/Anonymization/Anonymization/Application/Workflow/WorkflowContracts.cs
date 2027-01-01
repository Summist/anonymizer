using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Публичный контракт приватного сценария анализа, ревью, экспорта и восстановления.
/// </summary>
public interface IAnonymizationWorkflowService
{
    /// <summary>
    /// Создаёт задание анализа принадлежащего пользователю файла.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> CreateAsync(
        Guid ownerId,
        string fileName,
        byte[] content,
        CancellationToken token);

    /// <summary>
    /// Возвращает только задания пользователя.
    /// </summary>
    Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
        Guid ownerId,
        CancellationToken token);

    /// <summary>
    /// Возвращает состояние и проверенный текст для ревью.
    /// </summary>
    Task<Result<WorkflowJobDetail, OperationError>> GetAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token);

    /// <summary>
    /// Фиксирует выбранные диапазоны и ставит экспорт в очередь.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
        Guid ownerId,
        Guid id,
        long version,
        IReadOnlyList<WorkflowSelection> selections,
        CancellationToken token);

    /// <summary>
    /// Ставит в очередь восстановление файла с маркерами данного задания.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> QueueRestoreAsync(
        Guid ownerId,
        Guid id,
        long version,
        string fileName,
        byte[] content,
        CancellationToken token);

    /// <summary>
    /// Возвращает доступный пользователю завершённый артефакт.
    /// </summary>
    Task<Result<WorkflowDownload, OperationError>> DownloadAsync(
        Guid ownerId,
        Guid id,
        string kind,
        CancellationToken token);

    /// <summary>
    /// Отменяет незавершённое задание с проверкой версии.
    /// </summary>
    Task<Result<WorkflowJobSummary, OperationError>> CancelAsync(
        Guid ownerId,
        Guid id,
        long version,
        CancellationToken token);

    /// <summary>
    /// Удаляет завершённое задание, его каталог и артефакты.
    /// </summary>
    Task<Result<bool, OperationError>> DeleteAsync(
        Guid ownerId,
        Guid id,
        CancellationToken token);
}

/// <summary>
/// Диапазон кандидата в одном сегменте документа.
/// </summary>
/// <param name="SegmentIndex">Индекс сегмента.</param>
/// <param name="Start">Начало в UTF-16.</param>
/// <param name="Length">Длина в UTF-16.</param>
/// <param name="Category">Категория данных.</param>
public sealed record WorkflowSelection(
    int SegmentIndex,
    int Start,
    int Length,
    EntityCategory Category);

/// <summary>
/// Текст сегмента, доступный только владельцу для ревью.
/// </summary>
/// <param name="Index">Индекс сегмента.</param>
/// <param name="Text">Исходный текст.</param>
public sealed record WorkflowSegment(
    int Index,
    string Text)
{
    /// <inheritdoc />
    public override string ToString() => $"WorkflowSegment {{ Index = {Index} }}";
}

/// <summary>
/// Детали приватного задания с результатом анализа.
/// </summary>
/// <param name="Summary">Безопасное состояние задания.</param>
/// <param name="FileName">Имя исходного файла.</param>
/// <param name="Segments">Сегменты для ревью.</param>
/// <param name="Findings">Кандидаты.</param>
/// <param name="HasExport">Есть завершённый экспорт.</param>
/// <param name="HasRestore">Есть восстановленный файл.</param>
/// <param name="Selections">Выбор при предыдущем ревью, если он уже сохранён.</param>
/// <param name="CanRestore">Можно поставить восстановление в очередь.</param>
/// <param name="RestoreCount">Число сохранённых восстановленных ревизий.</param>
public sealed record WorkflowJobDetail(
    WorkflowJobSummary Summary,
    string FileName,
    IReadOnlyList<WorkflowSegment> Segments,
    IReadOnlyList<WorkflowSelection> Findings,
    bool HasExport,
    bool HasRestore,
    IReadOnlyList<WorkflowSelection>? Selections = null,
    bool CanRestore = false,
    int RestoreCount = 0)
{
    /// <inheritdoc />
    public override string ToString() => $"WorkflowJobDetail {{ Id = {Summary.Id} }}";
}

/// <summary>
/// Авторизованный файл для загрузки владельцем.
/// </summary>
/// <param name="FileName">Безопасное имя для ответа.</param>
/// <param name="Content">Содержимое файла.</param>
public sealed record WorkflowDownload(
    string FileName,
    byte[] Content)
{
    /// <inheritdoc />
    public override string ToString() => "WorkflowDownload";
}

/// <summary>
/// Оповещает владельца о сохранённом состоянии.
/// </summary>
public interface IWorkflowProgressPublisher
{
    /// <summary>
    /// Публикует только безопасные метаданные.
    /// </summary>
    Task PublishAsync(Guid ownerId, WorkflowJobSummary summary, CancellationToken token);
}

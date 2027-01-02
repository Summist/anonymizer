namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Определяет этапы жизненного цикла задания обезличивания.
/// </summary>
/// <remarks>
/// Числовые значения этапов сохраняются в данных задания и участвуют в проверке допустимых рабочих переходов.
/// Порядок чисел не означает, что все переходы между соседними этапами допустимы.
/// </remarks>
public enum WorkflowStage
{
    /// <summary>
    /// Ожидает анализа.
    /// </summary>
    Queued = 1,

    /// <summary>
    /// Выполняется анализ.
    /// </summary>
    Scanning = 2,

    /// <summary>
    /// Ожидает проверки находок пользователем.
    /// </summary>
    Review = 3,

    /// <summary>
    /// Ожидает формирования обезличенного файла.
    /// </summary>
    ExportQueued = 4,

    /// <summary>
    /// Выполняется формирование файла.
    /// </summary>
    Exporting = 5,

    /// <summary>
    /// Обезличенный файл сформирован.
    /// </summary>
    Exported = 6,

    /// <summary>
    /// Ожидает восстановления.
    /// </summary>
    RestoreQueued = 7,

    /// <summary>
    /// Выполняется восстановление.
    /// </summary>
    Restoring = 8,

    /// <summary>
    /// Восстановление завершено.
    /// </summary>
    Restored = 9,

    /// <summary>
    /// Операция завершилась ошибкой.
    /// </summary>
    Failed = 10,

    /// <summary>
    /// Задание отменено.
    /// </summary>
    Cancelled = 11,

    /// <summary>
    /// Нужна повторная проверка находок или оставшихся данных.
    /// </summary>
    NeedsReview = 12
}

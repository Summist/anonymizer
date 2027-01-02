namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Определяет назначение независимой последовательности пакетов задания.
/// </summary>
/// <remarks>
/// Значения используются при сохранении пакетов: числовые идентификаторы существующих видов нельзя менять без согласования формата хранилища.
/// </remarks>
public enum WorkflowBatchKind
{
    /// <summary>
    /// Извлечённые текстовые сегменты документа.
    /// </summary>
    Segments = 1,

    /// <summary>
    /// Кандидаты персональных данных для ревью.
    /// </summary>
    Findings = 2,

    /// <summary>
    /// Зафиксированный набор выбранных замен.
    /// </summary>
    Selections = 3,

    /// <summary>
    /// Обратимый каталог маркеров задания.
    /// </summary>
    Catalog = 4,

    /// <summary>
    /// Дополнительный результат обработки.
    /// </summary>
    Result = 5
}

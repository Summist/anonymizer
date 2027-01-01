namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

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
    public override string ToString()
    {
        return nameof(WorkflowBatchPage);
    }
}

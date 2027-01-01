namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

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
    public override string ToString()
    {
        return nameof(WorkflowBatch);
    }
}

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Исходное значение и категория для пакетного выделения маркеров.
/// </summary>
public sealed record WorkflowMarkerValue(
    EntityCategory Category,
    string Original)
{
    /// <summary>
    /// Возвращает безопасное описание без исходного значения.
    /// </summary>
    public override string ToString()
    {
        return nameof(WorkflowMarkerValue);
    }
}

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Определяет область анализа и начальный выбор скрываемых категорий одного документа.
/// </summary>
/// <param name="AnalyzeCategories">Категории для поиска. При отсутствии ищутся все.</param>
/// <param name="HideCategories">Подмножество для скрытия. При отсутствии выбираются все найденные категории.</param>
public sealed record WorkflowAnalysisOptions(
    EntityCategory[]? AnalyzeCategories,
    EntityCategory[]? HideCategories)
{
    /// <summary>
    /// Проверяет, что выбор однозначен и все скрываемые категории входят в область анализа.
    /// </summary>
    public bool IsValid()
    {
        // Явно пустой поиск недопустим. Пустое скрытие разрешает ручной выбор в ревью.
        if (AnalyzeCategories is { Length: 0 })
        {
            return false;
        }

        if (AnalyzeCategories is not null &&
            (AnalyzeCategories.Any(category => !Enum.IsDefined(category)) ||
             AnalyzeCategories.Distinct().Count() != AnalyzeCategories.Length))
        {
            return false;
        }

        return HideCategories is null ||
               (HideCategories.All(category => Enum.IsDefined(category) && Analyzes(category)) &&
                HideCategories.Distinct().Count() == HideCategories.Length);
    }

    /// <summary>
    /// Определяет, должна ли находка участвовать в анализе и контроле остатков.
    /// </summary>
    public bool Analyzes(EntityCategory category)
    {
        // Прежние задания не ограничивали поиск.
        return AnalyzeCategories is null || AnalyzeCategories.Contains(category);
    }

    /// <summary>
    /// Выбирает непересекающиеся диапазоны обычного документа, отдавая приоритет более длинным.
    /// </summary>
    public List<WorkflowSelection> SelectInitial(IReadOnlyList<WorkflowSelection> findings)
    {
        // Позиции из разных сегментов сравнивать между собой нельзя.
        var selected = new List<WorkflowSelection>();
        int lastSegment = -1;
        int end = 0;

        foreach (WorkflowSelection finding in findings
            .Where(item => Hides(item.Category))
            .OrderBy(item => item.SegmentIndex)
            .ThenBy(item => item.Start)
            .ThenByDescending(item => item.Length)
            .ThenBy(item => item.Category))
        {
            if (finding.SegmentIndex == lastSegment && finding.Start < end)
            {
                continue;
            }

            selected.Add(finding);
            lastSegment = finding.SegmentIndex;
            end = checked(finding.Start + finding.Length);
        }

        return selected;
    }

    /// <summary>
    /// Определяет начальное состояние переключателя категории до ручной правки.
    /// </summary>
    public bool Hides(EntityCategory category)
    {
        // Ревью может изменить выбор, но не расширяет первоначальную область поиска.
        return Analyzes(category) && (HideCategories is null || HideCategories.Contains(category));
    }
}

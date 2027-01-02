using Anonymizer.BuildingBlocks.Results;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Проверяет входы приватного сценария до записи задания.
/// </summary>
/// <remarks>
/// Описывает ограничения сценария обработки документов в памяти. Проверки размера, имени, формата и выбранных диапазонов выполняются до сохранения.
/// Потоковый сценарий дополнительно использует собственные ограничения порций и артефактов.
/// </remarks>
public static class WorkflowInput
{
    /// <summary>
    /// Максимальный размер файла или результата сценария обработки в памяти в байтах (4 МиБ).
    /// </summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;
    /// <summary>
    /// Максимальная суммарная длина извлечённого исходного текста в единицах UTF-16.
    /// </summary>
    public const int MaxTextLength = 4_000_000;
    /// <summary>
    /// Максимальная суммарная длина текста документа с маркерами в единицах UTF-16 при проверке или восстановлении.
    /// </summary>
    public const int MaxMarkedTextLength = 7_500_000;
    /// <summary>
    /// Максимальное число уникальных строк, результаты сканирования которых сохраняются в кэше одного этапа задания.
    /// </summary>
    public const int MaxCachedScanResults = 16_000;
    /// <summary>
    /// Предельное число кандидатов или выбранных находок в сценарии обработки в памяти.
    /// </summary>
    public const int MaxFindings = 30_000;

    /// <summary>
    /// Проверяет имя, поддерживаемый формат и размер входного файла.
    /// </summary>
    /// <param name="fileName">Простое имя входного файла с расширением, без компонентов пути и управляющих символов.</param>
    /// <param name="content">Непустое бинарное содержимое файла в пределах допустимого размера.</param>
    /// <returns>Внутреннее представление документа с нормализованным расширением либо безопасная ошибка проверки входных данных.</returns>
    /// <remarks>
    /// Допускаются TXT, Markdown, CSV, DOCX и XLSX. Здесь проверяются имя, расширение и размер; разбор формата и антивирусная проверка выполняются отдельно.
    /// </remarks>
    public static Result<WorkflowDocument, OperationError> CreateDocument(
        string fileName,
        byte[] content)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName.Length > 160 ||
            fileName.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            fileName.Any(char.IsControl))
        {
            return WorkflowErrors.Input("anonymization.invalid_file_name");
        }

        if (content is null || content.Length is <= 0 or > MaxFileBytes)
        {
            return WorkflowErrors.Input("anonymization.invalid_file_size");
        }

        string extension = Path.GetExtension(fileName).ToLowerInvariant();

        if (extension is not (".txt" or ".md" or ".csv" or ".docx" or ".xlsx"))
        {
            return WorkflowErrors.Input("anonymization.unsupported_format");
        }

        return new WorkflowDocument(
            fileName,
            extension,
            content);
    }

    /// <summary>
    /// Проверяет выбранные диапазоны, категории и отсутствие пересечений.
    /// </summary>
    /// <param name="segments">Сегменты исходного документа с уникальными индексами.</param>
    /// <param name="selections">Выбранные диапазоны исходных сегментов и категории замен.</param>
    /// <returns>Упорядоченный список уникальных непересекающихся выборов либо безопасная ошибка.</returns>
    /// <remarks>
    /// Точные повторы удаляются. Начало и длина проверяются в единицах UTF-16; границы не могут разрезать суррогатную пару.
    /// Пересечения в одном сегменте отклоняются, даже если категории отличаются.
    /// </remarks>
    public static Result<List<WorkflowSelection>, OperationError> ValidateSelections(
        IReadOnlyList<WorkflowSegment> segments,
        IReadOnlyList<WorkflowSelection> selections)
    {
        if (selections is null || selections.Count > MaxFindings)
        {
            return WorkflowErrors.Input("anonymization.invalid_selection");
        }

        var segmentMap = segments.ToDictionary(segment => segment.Index);

        if (selections.Any(selection => selection is null))
        {
            return WorkflowErrors.Input("anonymization.invalid_selection");
        }

        var ordered = selections
            .Distinct()
            .OrderBy(selection => selection.SegmentIndex)
            .ThenBy(selection => selection.Start)
            .ThenBy(selection => selection.Length)
            .ThenBy(selection => selection.Category)
            .ToList();

        WorkflowSelection? previous = null;

        foreach (WorkflowSelection selection in ordered)
        {
            if (!segmentMap.TryGetValue(
                    selection.SegmentIndex,
                    out WorkflowSegment? segment) ||
                !Enum.IsDefined(selection.Category) ||
                selection.Start < 0 ||
                selection.Length <= 0 ||
                selection.Start > segment.Text.Length - selection.Length)
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            int end = selection.Start + selection.Length;

            if (!IsBoundary(segment.Text, selection.Start) || !IsBoundary(segment.Text, end))
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            if (previous is not null &&
                previous.SegmentIndex == selection.SegmentIndex &&
                previous.Start + previous.Length > selection.Start)
            {
                return WorkflowErrors.Input("anonymization.overlapping_selection");
            }

            previous = selection;
        }

        return ordered;
    }

    /// <summary>
    /// Проверяет, что позиция не разрезает суррогатную пару.
    /// </summary>
    /// <param name="text">Текст исходного сегмента.</param>
    /// <param name="position">Предварительно проверенная позиция внутри текста или на его границе.</param>
    /// <returns>Истина, если позиция не разделяет суррогатную пару, иначе ложь.</returns>
    private static bool IsBoundary(
        string text,
        int position)
    {
        return position == 0 || position == text.Length ||
               !char.IsSurrogatePair(text[position - 1], text[position]);
    }
}

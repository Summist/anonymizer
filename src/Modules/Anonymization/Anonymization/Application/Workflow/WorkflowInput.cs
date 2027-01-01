using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Проверяет входы приватного сценария до записи задания.
/// </summary>
internal static class WorkflowInput
{
    internal const int MaxFileBytes = 4 * 1024 * 1024;
    internal const int MaxTextLength = 4_000_000;
    internal const int MaxMarkedTextLength = 7_500_000;
    internal const int MaxCachedScanResults = 16_000;
    internal const int MaxFindings = 30_000;

    /// <summary>
    /// Проверяет имя, поддерживаемый формат и размер входного файла.
    /// </summary>
    internal static Result<WorkflowDocument, OperationError> CreateDocument(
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
    internal static Result<List<WorkflowSelection>, OperationError> ValidateSelections(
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
    private static bool IsBoundary(
        string text,
        int position)
    {
        return position == 0 || position == text.Length ||
               !char.IsSurrogatePair(text[position - 1], text[position]);
    }
}

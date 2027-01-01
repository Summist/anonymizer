using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Находит видимые остаточные данные в исходных координатах до и после пользовательского ревью.
/// </summary>
internal static class ResidualCandidatePlanner
{
    /// <summary>
    /// Ограничивает повторные поиски, поскольку удаление контекста меняет результаты NER.
    /// </summary>
    private const int MaximumRounds = 16;

    /// <summary>
    /// Ограничивает количество кандидатов одного сегмента.
    /// </summary>
    internal const int MaximumCandidatesPerSegment = 1_000_000;

    /// <summary>
    /// Расширяет исходный набор кандидатов до устойчивого непересекающегося выбора перед ревью.
    /// </summary>
    internal static async Task<Result<IReadOnlyList<FindingDto>, OperationError>> CloseDefaultAsync(
        string original,
        IReadOnlyList<FindingDto> findings,
        WorkflowScanResultCache cache,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(cache);

        token.ThrowIfCancellationRequested();

        if (findings.Count > MaximumCandidatesPerSegment)
        {
            return LimitError();
        }

        if (findings.Count == 0)
        {
            return findings;
        }

        var known = new HashSet<FindingDto>(findings);

        FindingDto[] ordered = Order(known);
        FindingDto[] selected = SelectDefaults(ordered);

        for (int round = 0; round < MaximumRounds; round++)
        {
            Result<IReadOnlyList<FindingDto>, OperationError> result = await FindUnexpectedAsync(
                original,
                selected,
                [],
                cache,
                token).ConfigureAwait(false);

            if (result.Value is OperationError error)
            {
                return error;
            }

            var unexpected = (IReadOnlyList<FindingDto>)result.Value;

            if (unexpected.Count == 0)
            {
                return ordered;
            }

            bool changed = false;

            foreach (FindingDto candidate in unexpected)
            {
                token.ThrowIfCancellationRequested();

                if (known.Add(candidate))
                {
                    changed = true;

                    if (known.Count > MaximumCandidatesPerSegment)
                    {
                        return LimitError();
                    }
                }
            }

            if (!changed)
            {
                return LimitError();
            }

            ordered = Order(known);

            FindingDto[] nextSelected = SelectDefaults(ordered);

            // Новые кандидаты появляются только на ещё видимых частях сегмента.
            // Поэтому повторная сортировка не имеет права снять прежний выбранный диапазон.
            var nextSet = new HashSet<FindingDto>(nextSelected);

            if (!selected.All(nextSet.Contains))
            {
                return WorkflowErrors.Input("anonymization.residual_selection_conflict");
            }

            selected = nextSelected;
        }

        // Последний проход подтверждает, что предел достигнут уже после сходимости,
        // а не оставляет необработанную новую находку.
        Result<IReadOnlyList<FindingDto>, OperationError> lastCheck = await FindUnexpectedAsync(
            original,
            selected,
            [],
            cache,
            token).ConfigureAwait(false);

        if (lastCheck.Value is OperationError lastError)
        {
            return lastError;
        }

        if (((IReadOnlyList<FindingDto>)lastCheck.Value).Count != 0)
        {
            return LimitError();
        }

        return ordered;
    }

    /// <summary>
    /// Возвращает новые остаточные диапазоны, исключая точные явно оставленные кандидаты.
    /// </summary>
    internal static async Task<Result<IReadOnlyList<FindingDto>, OperationError>> FindUnexpectedAsync(
        string original,
        IReadOnlyList<FindingDto> selected,
        IReadOnlyList<FindingDto> rejected,
        WorkflowScanResultCache cache,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(rejected);
        ArgumentNullException.ThrowIfNull(cache);

        token.ThrowIfCancellationRequested();

        FindingDto[] ranges = Order(selected);

        long previousEnd = 0;

        foreach (FindingDto range in ranges)
        {
            if (!IsValidRange(
                    original,
                    range) ||
                range.Start < previousEnd)
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            previousEnd = range.Start + range.Length;
        }

        string masked = original;

        if (ranges.Length > 0)
        {
            char[] characters = original.ToCharArray();

            foreach (FindingDto range in ranges)
            {
                characters.AsSpan(
                    (int)range.Start,
                    (int)range.Length).Fill(' ');
            }

            masked = new string(characters);

            characters.AsSpan().Clear();
        }

        if (string.IsNullOrWhiteSpace(masked))
        {
            return (IReadOnlyList<FindingDto>)[];
        }

        // Маска имеет ровно ту же длину, что оригинал. Она не включает текст
        // маркеров и одинаково воспроизводится до ревью и после точной проверки файла.
        IReadOnlyList<FindingDto> residual = await cache.GetAsync(
            masked,
            token).ConfigureAwait(false);

        return ProjectVisible(
            original,
            ranges,
            residual,
            rejected,
            token);
    }

    /// <summary>
    /// Переносит найденные диапазоны на видимые части исходного сегмента, включая разрывы маски.
    /// </summary>
    private static Result<IReadOnlyList<FindingDto>, OperationError> ProjectVisible(
        string original,
        FindingDto[] selected,
        IReadOnlyList<FindingDto> residual,
        IReadOnlyList<FindingDto> rejected,
        CancellationToken token)
    {
        if (residual.Count > MaximumCandidatesPerSegment)
        {
            return LimitError();
        }

        var retained = new HashSet<FindingDto>(rejected);
        var projected = new HashSet<FindingDto>();

        int first = 0;

        // Кэш возвращает находки в порядке возрастания начальной позиции.
        foreach (FindingDto candidate in residual)
        {
            token.ThrowIfCancellationRequested();

            if (!IsValidRange(
                original,
                candidate))
            {
                return WorkflowErrors.Input("anonymization.invalid_document");
            }

            int start = (int)candidate.Start;
            int end = (int)(candidate.Start + candidate.Length);

            while (first < selected.Length &&
                   selected[first].Start + selected[first].Length <= start)
            {
                first++;
            }

            int cursor = start;
            int index = first;

            while (index < selected.Length && selected[index].Start < end)
            {
                FindingDto removed = selected[index];

                int removedStart = (int)removed.Start;

                if (cursor < removedStart)
                {
                    AddPiece(
                        original,
                        cursor,
                        removedStart,
                        candidate.Category,
                        trim: true,
                        retained,
                        projected);
                }

                cursor = Math.Max(
                    cursor,
                    (int)(removed.Start + removed.Length));

                index++;
            }

            if (cursor < end)
            {
                AddPiece(
                    original,
                    cursor,
                    end,
                    candidate.Category,
                    trim: index != first,
                    retained,
                    projected);
            }

            if (projected.Count > MaximumCandidatesPerSegment)
            {
                return LimitError();
            }
        }

        return Order(projected);
    }

    /// <summary>
    /// Добавляет непустую видимую часть, не включая в новую находку уже закрытый диапазон.
    /// </summary>
    private static void AddPiece(
        string original,
        int start,
        int end,
        EntityCategory category,
        bool trim,
        HashSet<FindingDto> retained,
        HashSet<FindingDto> projected)
    {
        if (trim)
        {
            while (start < end && char.IsWhiteSpace(original[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(original[end - 1]))
            {
                end--;
            }
        }

        if (start >= end ||
            original.AsSpan(
                start,
                end - start).IsWhiteSpace())
        {
            return;
        }

        var candidate = new FindingDto(
            start,
            end - start,
            category);

        if (!retained.Contains(candidate))
        {
            projected.Add(candidate);
        }
    }

    /// <summary>
    /// Выбирает тот же максимальный исходный непересекающийся набор, что и пакетный анализ.
    /// </summary>
    private static FindingDto[] SelectDefaults(FindingDto[] ordered)
    {
        var selected = new List<FindingDto>();
        long selectedEnd = 0;

        foreach (FindingDto candidate in ordered)
        {
            if (candidate.Start >= selectedEnd)
            {
                selected.Add(candidate);

                selectedEnd = candidate.Start + candidate.Length;
            }
        }

        return selected.ToArray();
    }

    /// <summary>
    /// Сохраняет единый детерминированный порядок выбора кандидатов для анализа и ревью.
    /// </summary>
    private static FindingDto[] Order(IEnumerable<FindingDto> values)
    {
        return values
            .OrderBy(finding => finding.Start)
            .ThenByDescending(finding => finding.Length)
            .ThenBy(finding => finding.Category)
            .ToArray();
    }

    /// <summary>
    /// Проверяет диапазон в исходных координатах и границы суррогатных пар.
    /// </summary>
    private static bool IsValidRange(
        string original,
        FindingDto candidate)
    {
        return Enum.IsDefined(candidate.Category) &&
            TextRange.TryCreate(
                candidate.Start,
                candidate.Length,
                out TextRange range,
                out _) &&
            SourceText.ValidateRangeCore(
                original.AsSpan(),
                0,
                range) is null;
    }

    /// <summary>
    /// Формирует безопасный отказ при невозможности завершить ограниченное остаточное сканирование.
    /// </summary>
    private static OperationError LimitError()
    {
        return WorkflowErrors.Input("anonymization.residual_limit");
    }
}

/// <summary>
/// Описывает новый видимый кандидат исходного сегмента для повторного ревью без исходного текста.
/// </summary>
internal sealed record ResidualIssue(
    int SegmentIndex,
    int Start,
    int Length,
    EntityCategory Category);

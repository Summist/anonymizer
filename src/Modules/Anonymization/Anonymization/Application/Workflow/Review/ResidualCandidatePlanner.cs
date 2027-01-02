using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Находит видимые остаточные данные в исходных координатах до и после пользовательского ревью.
/// </summary>
/// <remarks>
/// Повторное сканирование выполняется по тексту той же длины с замаскированными выбранными диапазонами. Поэтому
/// новые кандидаты доступны для последующего пользовательского ревью в исходных координатах.
/// </remarks>
public sealed class ResidualCandidatePlanner
{
    /// <summary>
    /// Ограничивает повторные поиски, поскольку удаление контекста меняет результаты NER.
    /// </summary>
    private const int MaximumRounds = 16;

    /// <summary>
    /// Ограничивает количество кандидатов одного сегмента.
    /// </summary>
    public const int MaximumCandidatesPerSegment = 1_000_000;

    private readonly WorkflowScanResultCache _cache;

    /// <summary>
    /// Связывает повторный поиск с выбором категорий конкретного этапа задания.
    /// </summary>
    /// <param name="cache">Кеш результатов анализа исходного и замаскированного текста.</param>
    public ResidualCandidatePlanner(WorkflowScanResultCache cache)
    {
        // Один и тот же текст может иметь разные результаты в разных заданиях.
        ArgumentNullException.ThrowIfNull(cache);

        _cache = cache;
    }

    /// <summary>
    /// Расширяет исходный набор кандидатов до устойчивого непересекающегося выбора перед ревью.
    /// </summary>
    /// <param name="original">Исходный текст сегмента.</param>
    /// <param name="findings">Первичный набор кандидатов.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Упорядоченный устойчивый набор кандидатов либо безопасная ошибка конфликта или превышения лимита.</returns>
    /// <remarks>
    /// На каждом раунде новые кандидаты не должны отменять прежний выбранный диапазон. Число раундов и число
    /// кандидатов ограничены; последний проход подтверждает сходимость.
    /// </remarks>
    public async Task<Result<IReadOnlyList<FindingDto>, OperationError>> CloseDefaultAsync(
        string original,
        IReadOnlyList<FindingDto> findings,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(findings);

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
                token).ConfigureAwait(false);

            IReadOnlyList<FindingDto> unexpected;

            switch (result)
            {
                case OperationError error:
                    return error;
                case IReadOnlyList<FindingDto> candidates:
                    unexpected = candidates;
                    break;
                default:
                    throw new InvalidOperationException("Отсутствует результат повторного поиска.");
            }

            if (!unexpected.Any(_cache.IsInitiallyHidden))
            {
                return ordered;
            }

            bool changed = false;

            foreach (FindingDto candidate in unexpected)
            {
                token.ThrowIfCancellationRequested();

                if (!_cache.IsInitiallyHidden(candidate))
                {
                    continue;
                }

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
            token).ConfigureAwait(false);

        return lastCheck switch
        {
            OperationError error => error,
            IReadOnlyList<FindingDto> remaining when remaining.Any(_cache.IsInitiallyHidden) => LimitError(),
            IReadOnlyList<FindingDto> => ordered
        };
    }

    /// <summary>
    /// Возвращает новые остаточные диапазоны, исключая точные явно оставленные кандидаты.
    /// </summary>
    /// <param name="original">Исходный текст сегмента.</param>
    /// <param name="selected">Подтверждённые непересекающиеся диапазоны для маскирования.</param>
    /// <param name="rejected">Кандидаты, которые должны остаться открытыми по явному решению пользователя.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Новые видимые кандидаты в исходных координатах либо безопасная ошибка операции.</returns>
    /// <remarks>
    /// Выбранные диапазоны заменяются пробелами без изменения длины текста. Точное совпадение диапазона и
    /// категории с отклонённым кандидатом не предлагается повторно.
    /// </remarks>
    public async Task<Result<IReadOnlyList<FindingDto>, OperationError>> FindUnexpectedAsync(
        string original,
        IReadOnlyList<FindingDto> selected,
        IReadOnlyList<FindingDto> rejected,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(rejected);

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
        IReadOnlyList<FindingDto> residual = await _cache.GetAsync(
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
    /// <param name="original">Исходный текст сегмента.</param>
    /// <param name="selected">Упорядоченные непересекающиеся замаскированные диапазоны.</param>
    /// <param name="residual">Кандидаты в координатах текста после маскирования.</param>
    /// <param name="rejected">Точные кандидаты, отвергнутые при ревью.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Упорядоченные новые видимые диапазоны либо безопасная ошибка операции.</returns>
    /// <remarks>
    /// Находка может пересекать несколько частей маски. Она разбивается на видимые участки; количество
    /// кандидатов контролируется до и после проекции.
    /// </remarks>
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
    /// <param name="original">Исходный текст сегмента.</param>
    /// <param name="start">Начальная позиция видимой части.</param>
    /// <param name="end">Исключающая конечная позиция видимой части.</param>
    /// <param name="category">Категория остаточного кандидата.</param>
    /// <param name="trim">Признак удаления пробельных краёв полученного диапазона.</param>
    /// <param name="retained">Множество явно оставленных кандидатов.</param>
    /// <param name="projected">Множество новых предложений, пополняемое методом.</param>
    /// <remarks>
    /// Пустой или полностью пробельный участок не становится находкой. Точные дубликаты и ранее отклонённые
    /// кандидаты не добавляются.
    /// </remarks>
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
    /// Последовательно выбирает непересекающиеся кандидаты по стандартному порядку анализа.
    /// </summary>
    /// <param name="ordered">Кандидаты после детерминированной сортировки.</param>
    /// <returns>Непересекающийся набор для выбора по умолчанию.</returns>
    /// <remarks>
    /// Алгоритм жадный: при одинаковом начале сначала рассматривается более длинный диапазон. Оптимальность по
    /// общему числу или длине находок не требуется.
    /// </remarks>
    private FindingDto[] SelectDefaults(FindingDto[] ordered)
    {
        var selected = new List<FindingDto>();
        long selectedEnd = 0;

        foreach (FindingDto candidate in ordered)
        {
            if (candidate.Start >= selectedEnd && _cache.IsInitiallyHidden(candidate))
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
    /// <param name="values">Набор кандидатов для сортировки.</param>
    /// <returns>Массив по возрастанию начала, затем убыванию длины, затем по категории.</returns>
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
    /// <param name="original">Исходный текст сегмента.</param>
    /// <param name="candidate">Кандидат с локальными координатами и категорией.</param>
    /// <returns>true для известной категории и корректного диапазона, иначе false.</returns>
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
    /// <returns>Безопасная ошибка превышения лимита остаточного анализа.</returns>
    private static OperationError LimitError()
    {
        return WorkflowErrors.Input("anonymization.residual_limit");
    }
}

/// <summary>
/// Описывает новый видимый кандидат исходного сегмента для повторного ревью без исходного текста.
/// </summary>
/// <param name="SegmentIndex">Индекс исходного сегмента.</param>
/// <param name="Start">Начальная локальная позиция видимого диапазона.</param>
/// <param name="Length">Длина видимого диапазона.</param>
/// <param name="Category">Категория предлагаемой находки.</param>
/// <remarks>
/// Предложение не содержит исходного текста и относится к координатам до замены.
/// </remarks>
public sealed record ResidualIssue(
    int SegmentIndex,
    int Start,
    int Length,
    EntityCategory Category);

using Anonymizer.Anonymization.Application.Features.ScanText;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Переиспользует результаты одинаковых сегментов в ограниченном кэше текущего анализа.
/// </summary>
public sealed class WorkflowScanResultCache
{
    /// <summary>
    /// Максимальное число разных исходных значений одного рабочего анализа.
    /// </summary>
    private const int MaximumEntries = 20_000;

    /// <summary>
    /// Предельная длина кэшируемого сегмента, покрывающая текст ячейки Excel.
    /// </summary>
    private const int MaximumCachedTextLength = 32_768;

    /// <summary>
    /// Максимальная суммарная длина чувствительного текста в единицах UTF-16.
    /// </summary>
    private const int MaximumCharacters = 8_000_000;

    /// <summary>
    /// Предельное число находок в одной кэшируемой записи.
    /// </summary>
    private const int MaximumFindingsPerEntry = 512;

    /// <summary>
    /// Максимальное суммарное число находок ограниченного кэша.
    /// </summary>
    private const int MaximumFindings = 100_000;

    /// <summary>
    /// Обработчик полного сканирования сегмента без изменения набора детекторов.
    /// </summary>
    private readonly ScanTextQueryHandler _handler;

    /// <summary>
    /// Результаты по точному исходному тексту с учётом регистра и пробелов.
    /// </summary>
    private readonly Dictionary<string, LinkedListNode<ScanCacheEntry>> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Порядок использования записей, от самой свежей к наиболее давней.
    /// </summary>
    private readonly LinkedList<ScanCacheEntry> _recent = new();

    /// <summary>
    /// Суммарная длина чувствительного текста текущих записей.
    /// </summary>
    private int _characters;

    /// <summary>
    /// Суммарное число находок текущих записей.
    /// </summary>
    private int _findings;

    /// <summary>
    /// Создаёт кэш для текущего задания, не разделяемый владельцами и рабочими поколениями.
    /// </summary>
    /// <param name="handler">Обработчик полного сканирования сегмента.</param>
    public WorkflowScanResultCache(ScanTextQueryHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        _handler = handler;
    }

    /// <summary>
    /// Возвращает кандидатов в порядке начала, большей длины и категории при совпадении начала.
    /// </summary>
    /// <param name="text">Исходный текст сегмента.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Упорядоченная последовательность кандидатов.</returns>
    public async Task<IReadOnlyList<FindingDto>> GetAsync(
        string text,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        bool cacheableText = text.Length <= MaximumCachedTextLength;

        if (cacheableText && _entries.TryGetValue(
                text,
                out LinkedListNode<ScanCacheEntry>? cached))
        {
            _recent.Remove(cached);
            _recent.AddFirst(cached);

            return cached.Value.Findings;
        }

        ScannedTextDto result = await _handler.HandleAsync(
            new ScanTextQuery(text),
            cancellationToken).ConfigureAwait(false);

        // Один и тот же непересекающийся выбор соответствует исходному UI:
        // при равном начале сначала рассматривается более длинная находка.
        FindingDto[] ordered = result.Findings
            .OrderBy(finding => finding.Start)
            .ThenByDescending(finding => finding.Length)
            .ThenBy(finding => finding.Category)
            .ToArray();

        if (cacheableText && ordered.Length <= MaximumFindingsPerEntry)
        {
            Store(
                text,
                ordered);
        }

        return ordered;
    }

    /// <summary>
    /// Добавляет результат, вытесняя только наиболее давно использованные записи до соблюдения лимитов.
    /// </summary>
    /// <param name="text">Исходный текст сегмента.</param>
    /// <param name="findings">Упорядоченные кандидаты.</param>
    private void Store(
        string text,
        FindingDto[] findings)
    {
        while (_entries.Count >= MaximumEntries ||
               _characters + text.Length > MaximumCharacters ||
               _findings + findings.Length > MaximumFindings)
        {
            // Отдельная запись гарантированно помещается в каждый общий лимит.
            LinkedListNode<ScanCacheEntry> oldest = _recent.Last!;
            ScanCacheEntry removed = oldest.Value;

            _recent.RemoveLast();
            _entries.Remove(removed.Text);

            _characters -= removed.Text.Length;
            _findings -= removed.Findings.Length;
        }

        LinkedListNode<ScanCacheEntry> added = _recent.AddFirst(
            new ScanCacheEntry(
                text,
                findings));

        _entries.Add(
            text,
            added);

        _characters += text.Length;
        _findings += findings.Length;
    }

    /// <summary>
    /// Связывает точный исходный текст с нормализованными координатами находок.
    /// </summary>
    /// <param name="Text">Исходное текстовое содержимое.</param>
    /// <param name="Findings">Упорядоченные координаты найденных кандидатов.</param>
    private sealed record ScanCacheEntry(
        string Text,
        FindingDto[] Findings);
}

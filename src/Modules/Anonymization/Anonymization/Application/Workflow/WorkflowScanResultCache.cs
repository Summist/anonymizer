using Anonymizer.Anonymization.Application.Features.ScanText;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Переиспользует результаты одинаковых коротких сегментов в пределах одного анализа.
/// </summary>
internal sealed class WorkflowScanResultCache
{
    private const int MaximumEntries = 2048;
    private const int MaximumCachedTextLength = 4096;
    private const int MaximumCharacters = 262_144;
    private const int MaximumFindingsPerEntry = 512;
    private const int MaximumFindings = 16_384;

    private readonly ScanTextQueryHandler _handler;
    private readonly Dictionary<string, FindingDto[]> _entries = new(StringComparer.Ordinal);

    private int _characters;
    private int _findings;

    /// <summary>
    /// Создаёт кэш для текущего задания, не разделяемый владельцами и рабочими поколениями.
    /// </summary>
    internal WorkflowScanResultCache(ScanTextQueryHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
    }

    /// <summary>
    /// Возвращает кандидатов в порядке начала, большей длины и категории при совпадении начала.
    /// </summary>
    internal async Task<IReadOnlyList<FindingDto>> GetAsync(
        string text,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        bool cacheableText = text.Length <= MaximumCachedTextLength;

        if (cacheableText && _entries.TryGetValue(text, out FindingDto[]? cached))
        {
            return cached;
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
            if (_entries.Count >= MaximumEntries ||
                _characters + text.Length > MaximumCharacters ||
                _findings + ordered.Length > MaximumFindings)
            {
                _entries.Clear();
                _characters = 0;
                _findings = 0;
            }

            _entries.Add(text, ordered);
            _characters += text.Length;
            _findings += ordered.Length;
        }

        return ordered;
    }
}

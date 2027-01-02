using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Workflow;

/// <summary>
/// Проверяет точность и ограниченное вытеснение результатов повторного сканирования.
/// </summary>
public sealed class WorkflowScanResultCacheTests
{
    /// <summary>
    /// Проверяет повторное использование рабочего набора, превышающего старый предел в две тысячи записей.
    /// </summary>
    [Fact]
    public async Task GetAsync_SeventeenThousandDistinctRepeatedCells_ScansEachOnlyOnce()
    {
        const int distinctCount = 16_983;

        var detector = new CountingDetector();
        var cache = new WorkflowScanResultCache(new TextScanner([detector]));

        for (int pass = 0; pass < 2; pass++)
        {
            for (int index = 0; index < distinctCount; index++)
            {
                IReadOnlyList<FindingDto> findings = await cache.GetAsync(
                    $"synthetic-cell-{index}",
                    CancellationToken.None);

                Assert.Single(findings);
                Assert.Equal(new FindingDto(0, 1, EntityCategory.Phone), findings[0]);
            }
        }

        Assert.Equal(distinctCount, detector.CallCount);
    }

    /// <summary>
    /// Проверяет, что после заполнения кэша сохраняется недавно использованное значение.
    /// </summary>
    [Fact]
    public async Task GetAsync_EntryLimit_EvictsOnlyLeastRecentlyUsedValue()
    {
        const int maximumEntries = 20_000;

        var detector = new CountingDetector();
        var cache = new WorkflowScanResultCache(new TextScanner([detector]));

        for (int index = 0; index < maximumEntries; index++)
        {
            await cache.GetAsync(
                $"cell-{index}",
                CancellationToken.None);
        }

        await cache.GetAsync(
            "cell-0",
            CancellationToken.None);

        await cache.GetAsync(
            "new-cell",
            CancellationToken.None);

        Assert.Equal(maximumEntries + 1, detector.CallCount);

        await cache.GetAsync(
            "cell-0",
            CancellationToken.None);

        await cache.GetAsync(
            "cell-2",
            CancellationToken.None);

        Assert.Equal(maximumEntries + 1, detector.CallCount);

        await cache.GetAsync(
            "cell-1",
            CancellationToken.None);

        Assert.Equal(maximumEntries + 2, detector.CallCount);
    }

    /// <summary>
    /// Проверяет общий лимит символов и повторное использование длинных значений Excel.
    /// </summary>
    [Fact]
    public async Task GetAsync_CharacterLimit_PreservesRecentlyUsedLongCell()
    {
        const int maximumCachedCharacters = 8_000_000;
        string prefix = new('x', 32_760);
        const int suffixLength = 6;
        int fittingEntries = maximumCachedCharacters / (prefix.Length + suffixLength);

        var detector = new CountingDetector();
        var cache = new WorkflowScanResultCache(new TextScanner([detector]));

        for (int index = 0; index < fittingEntries; index++)
        {
            await cache.GetAsync(
                $"{prefix}{index:D6}",
                CancellationToken.None);
        }

        string first = $"{prefix}{0:D6}";
        string second = $"{prefix}{1:D6}";

        await cache.GetAsync(
            first,
            CancellationToken.None);

        await cache.GetAsync(
            $"{prefix}{fittingEntries:D6}",
            CancellationToken.None);

        Assert.Equal(fittingEntries + 1, detector.CallCount);

        await cache.GetAsync(
            first,
            CancellationToken.None);

        Assert.Equal(fittingEntries + 1, detector.CallCount);

        await cache.GetAsync(
            second,
            CancellationToken.None);

        Assert.Equal(fittingEntries + 2, detector.CallCount);
    }

    /// <summary>
    /// Проверяет независимый общий предел числа находок без очистки недавно использованных записей.
    /// </summary>
    [Fact]
    public async Task GetAsync_FindingsLimit_EvictsLeastRecentlyUsedValue()
    {
        const int findingsPerCell = 500;
        const int maximumCachedFindings = 100_000;
        const int fittingEntries = maximumCachedFindings / findingsPerCell;
        string prefix = new('x', findingsPerCell);

        var detector = new CountingDetector(findingsPerCell);
        var cache = new WorkflowScanResultCache(new TextScanner([detector]));

        for (int index = 0; index < fittingEntries; index++)
        {
            IReadOnlyList<FindingDto> findings = await cache.GetAsync(
                $"{prefix}{index}",
                CancellationToken.None);

            Assert.Equal(findingsPerCell, findings.Count);
        }

        await cache.GetAsync(
            prefix + "0",
            CancellationToken.None);

        await cache.GetAsync(
            prefix + fittingEntries,
            CancellationToken.None);

        Assert.Equal(fittingEntries + 1, detector.CallCount);

        await cache.GetAsync(
            prefix + "0",
            CancellationToken.None);

        Assert.Equal(fittingEntries + 1, detector.CallCount);

        await cache.GetAsync(
            prefix + "1",
            CancellationToken.None);

        Assert.Equal(fittingEntries + 2, detector.CallCount);
    }

    /// <summary>
    /// Проверяет точное сравнение текста и отсутствие общего кэша между анализами.
    /// </summary>
    [Fact]
    public async Task GetAsync_ExactTextAndIndependentAnalysis_DoesNotReuseDifferentValues()
    {
        var detector = new CountingDetector();
        var handler = new TextScanner([detector]);
        var firstCache = new WorkflowScanResultCache(handler);
        var secondCache = new WorkflowScanResultCache(handler);

        await firstCache.GetAsync(
            "Cell",
            CancellationToken.None);

        await firstCache.GetAsync(
            "Cell",
            CancellationToken.None);

        await firstCache.GetAsync(
            "cell",
            CancellationToken.None);

        await firstCache.GetAsync(
            "Cell ",
            CancellationToken.None);

        await secondCache.GetAsync(
            "Cell",
            CancellationToken.None);

        Assert.Equal(4, detector.CallCount);
    }

    /// <summary>
    /// Не вызывает специализированный детектор для исключённой категории.
    /// </summary>
    [Fact]
    public async Task GetAsync_ExcludedDetector_DoesNotRun()
    {
        // Детектор телефонов не нужен при поиске только почты.
        var detector = new CountingDetector();
        var cache = new WorkflowScanResultCache(
            new TextScanner([detector]),
            new WorkflowAnalysisOptions([EntityCategory.Email], null));

        IReadOnlyList<FindingDto> result = await cache.GetAsync("sample", CancellationToken.None);

        Assert.Empty(result);
        Assert.Equal(0, detector.CallCount);
    }

    /// <summary>
    /// Возвращает фиксированные координаты находок без дорогостоящего вывода модели.
    /// </summary>
    private sealed class CountingDetector : IEntityDetector, TextScanner.ICategorized
    {
        /// <summary>
        /// Объявляет единственную категорию тестового детектора.
        /// </summary>
        public bool Supports(EntityCategory category)
        {
            // Пропуск детектора проверяется счётчиком обращений.
            return category == EntityCategory.Phone;
        }

        private readonly int _findingCount;

        /// <summary>
        /// Создаёт детектор с известным числом непересекающихся кандидатов.
        /// </summary>
        internal CountingDetector(int findingCount = 1)
        {
            _findingCount = findingCount;
        }

        /// <summary>
        /// Количество вызовов полного сканирования.
        /// </summary>
        internal int CallCount { get; private set; }

        /// <summary>
        /// Возвращает заданное число уникальных односимвольных находок.
        /// </summary>
        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            CallCount++;

            var findings = new Finding[_findingCount];

            for (int index = 0; index < findings.Length; index++)
            {
                TextRange range = Assert.IsType<TextRange>(TextRange.Create(
                    index,
                    1).Value);

                findings[index] = Assert.IsType<Finding>(Finding.Create(
                    range,
                    EntityCategory.Phone).Value);
            }

            return Task.FromResult<IReadOnlyList<Finding>>(findings);
        }
    }
}

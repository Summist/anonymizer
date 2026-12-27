using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Benchmarks.Primitives;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Benchmarks;

/// <summary>
/// Проверяет сопоставимость входных данных стенда.
/// </summary>
public sealed class BenchmarkCorrectnessTests
{
    /// <summary>
    /// Проверяет, что при перемешивании сохраняется число повторений каждого диапазона,
    /// включая пустой диапазон и диапазон с разрывом суррогатной пары.
    /// </summary>
    /// <param name="failurePercent">Доля отказов в процентах.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public void CreateFailureRanges_ChangingOrder_PreservesRangeFrequencies(int failurePercent)
    {
        // Берём длину серии и обе доли отказов из сравнения способов проверки диапазонов.
        const int count = 16_384;
        TextRange[] grouped = PrimitiveInputs.CreateFailureRanges(count, failurePercent, grouped: true);
        TextRange[] mixed = PrimitiveInputs.CreateFailureRanges(count, failurePercent, grouped: false);

        // Сравниваем частоты по координатам, чтобы порядок не влиял на результат, а повторы не терялись.
        IEnumerable<KeyValuePair<TextRange, int>> expected = grouped
            .CountBy(range => range)
            .OrderBy(pair => pair.Key.Start)
            .ThenBy(pair => pair.Key.Length);
        IEnumerable<KeyValuePair<TextRange, int>> actual = mixed
            .CountBy(range => range)
            .OrderBy(pair => pair.Key.Start)
            .ThenBy(pair => pair.Key.Length);
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// Проверяет воспроизводимость перестановки и отличие от исходного порядка.
    /// </summary>
    [Fact]
    public void CreateFailureRanges_Mixed_RepeatsSamePermutation()
    {
        // Каждый запуск должен воспроизводить одну и ту же нагрузку.
        TextRange[] first = PrimitiveInputs.CreateFailureRanges(16_384, 50, grouped: false);
        Assert.Equal(first, PrimitiveInputs.CreateFailureRanges(16_384, 50, grouped: false));
        Assert.NotEqual(first, PrimitiveInputs.CreateFailureRanges(16_384, 50, grouped: true));
    }

    /// <summary>
    /// Сверяет все три способа чтения с выборкой по фиксированной сетке исходного документа.
    /// </summary>
    /// <param name="size">Ширина окна в кодовых единицах.</param>
    [Theory]
    [InlineData(64)]
    [InlineData(4096)]
    [InlineData(65536)]
    public void WindowReads_AllSizes_UseIdenticalFragments(int size)
    {
        // Независимо от границ окна читаем восемь единиц с шагом 64, учитывая границы символов.
        string text = PrimitiveInputs.CreateMixedText(131_072);
        var benchmark = new WindowValidationBenchmarks { WindowSize = size };
        benchmark.Setup();
        Assert.Equal(2048, benchmark.FragmentRanges.Length);
        long expected = 0;
        for (int position = 0; position < text.Length; position += 64)
        {
            int start = char.IsLowSurrogate(text[position]) ? position + 1 : position;
            int end = char.IsLowSurrogate(text[start + 8]) ? start + 7 : start + 8;
            TextRange range = benchmark.FragmentRanges[position / 64];
            Assert.Equal(start, range.Start);
            Assert.Equal(end, range.End);
            expected += 1 + end - start + text[start] + text[end - 1];
        }

        // Все варианты на одном документе обязаны выполнить одинаковый объём полезной работы.
        Assert.Equal(expected, benchmark.Read_FullTextControl());
        Assert.Equal(expected, benchmark.Read_PreparedWindows());
        Assert.Equal(expected, benchmark.BuildAndReadWindows());
    }

    /// <summary>
    /// Проверяет все пары режимов стенда, включая три детектора, и эталон примитивов.
    /// </summary>
    [Fact]
    public void ScanText_AllScenarios_MatchReference()
    {
        // Подготовка стенда должна отклонить любое расхождение до запуска замера.
        new ScanTextBenchmarks().Setup();
    }

    /// <summary>
    /// Проверяет, что повторы не скрывают отличия по длине и категории даже при одновременных запросах.
    /// </summary>
    [Fact]
    public async Task ScanText_ConcurrentMixedDuplicates_PreservesDistinctOrderedFindings()
    {
        // Перемешиваем уникальные находки и точные копии, включая одинаковое начало.
        Finding first = PrimitiveInputs.CreateFinding(16, 4, EntityCategory.Phone);
        Finding second = PrimitiveInputs.CreateFinding(16, 4, EntityCategory.Email);
        Finding third = PrimitiveInputs.CreateFinding(16, 6, EntityCategory.Phone);
        Finding last = PrimitiveInputs.CreateFinding(20, 2, EntityCategory.Inn);
        Finding[] input = [last, third, second, first, third, last, first, second];
        FindingDto[] expected =
        [
            new(16, 4, EntityCategory.Phone), new(16, 4, EntityCategory.Email),
            new(16, 6, EntityCategory.Phone), new(20, 2, EntityCategory.Inn)
        ];

        // Один и тот же источник можно читать параллельно, менять его порядок нельзя.
        var handler = new ScanTextQueryHandler(new ScanTextQueryValidator(),
            [SyntheticEntityDetector.FromReadyFindings(input)]);
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);
        await Parallel.ForAsync(0, 32, async (_, token) =>
        {
            ScanTextResult result = await handler.HandleAsync(query, token);
            Assert.Equal(expected, Assert.IsType<ScannedTextDto>(result.Value).Findings);
        });
        Assert.Equal(last, input[0]);
    }

    /// <summary>
    /// Проверяет сохранение уникальных находок для всех способов нормализации.
    /// </summary>
    [Fact]
    public void Candidates_DifferentOrdersAndDuplicates_MatchReference()
    {
        // Во всех вариантах проверяем каждое поле, включая повторяющиеся диапазоны.
        foreach (string order in new[] { "sorted", "reverse", "random" })
        {
            foreach (int duplicates in new[] { 0, 10, 50, 90 })
            {
                Finding[] input = ScanTextReference.CreateInput(1000, duplicates, order);
                FindingDto[] expected = ScanTextReference.Normalize(input);
                Assert.Equal(1000 - 10 * duplicates, expected.Length);
                Assert.Equal(expected, ScanTextCandidateBenchmarks.Hash(input, false));
                Assert.Equal(expected, ScanTextCandidateBenchmarks.Hash(input, true));
                Assert.Equal(expected, ScanTextCandidateBenchmarks.Compact(input));
            }
        }
    }

    /// <summary>
    /// Проверяет число завершённых операций и остановку до начала работы при отмене.
    /// </summary>
    [Fact]
    public void Throughput_CompletedCallsAndCancellation_AreAccountedFor()
    {
        // Независимый счётчик регистрирует каждый вызов во всех потоках.
        long calls = 0;
        long completed = ScanTextThroughputProbe.Measure(2, 50, () => Interlocked.Increment(ref calls),
            report: false, CancellationToken.None);
        Assert.True(completed > 0);
        Assert.Equal(calls, completed);

        // Уже отменённый запуск не должен выполнить ни одного дополнительного вызова.
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            ScanTextThroughputProbe.Measure(2, 50, () => Interlocked.Increment(ref calls), report: false, source.Token));
        Assert.Equal(completed, calls);
    }

    /// <summary>
    /// Проверяет порядок и точные повторы на границе двух выдач при смене направления.
    /// </summary>
    [Theory]
    [InlineData("sorted", 0)]
    [InlineData("reverse", 50)]
    [InlineData("random", 90)]
    public async Task ScanText_MultipleDetectors_MatchesIndependentOrder(string order, int duplicates)
    {
        // Второй детектор повторяет всю первую выдачу в противоположном порядке.
        Finding[] input = ScanTextReference.CreateInput(10_000, duplicates, order);
        FindingDto[] expected = ScanTextReference.Normalize(input);
        var handler = new ScanTextQueryHandler(new ScanTextQueryValidator(),
            [SyntheticEntityDetector.FromReadyFindings(input), SyntheticEntityDetector.FromReadyFindings(input.Reverse().ToArray())]);

        // После объединения должны остаться только уникальные тройки в каноническом порядке.
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(PrimitiveInputs.ScanText), CancellationToken.None);
        Assert.Equal(expected, Assert.IsType<ScannedTextDto>(result.Value).Findings);
    }

    /// <summary>Проверяет смешанную выдачу с повторами на разных размерах и порядках.</summary>
    [Theory]
    [InlineData(1_000, 99)]
    [InlineData(10_000, 90)]
    [InlineData(100_000, 90)]
    [InlineData(100_000, 0)]
    public async Task ScanText_ShuffledArrayAndList_MatchReference(int count, int duplicates)
    {
        // Один и тот же набор подаётся как массив и как список в другой перестановке.
        Finding[] input = ScanTextReference.CreateInput(count, duplicates, "random");
        FindingDto[] expected = ScanTextReference.Normalize(input);
        new Random(42).Shuffle(input);
        foreach (IReadOnlyList<Finding> values in new IReadOnlyList<Finding>[] { input, input.ToList() })
        {
            var handler = new ScanTextQueryHandler(new ScanTextQueryValidator(),
                [SyntheticEntityDetector.FromReadyFindings(values)]);
            ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(PrimitiveInputs.ScanText), CancellationToken.None);
            Assert.Equal(expected, Assert.IsType<ScannedTextDto>(result.Value).Findings);
        }
    }

    /// <summary>Проверяет смешанную выдачу с максимальной длиной и крайними координатами.</summary>
    [Fact]
    public async Task ScanText_MixedBoundaryCoordinates_RoundTripAllFields()
    {
        // Меняем направление и повторяем находки по обе стороны перехода.
        Finding whole = PrimitiveInputs.CreateFinding(0, 1_000_000, EntityCategory.Inn);
        Finding last = PrimitiveInputs.CreateFinding(999_999, 1, EntityCategory.Email);
        Finding start = PrimitiveInputs.CreateFinding(0, 1_000_000, EntityCategory.Phone);
        Finding[] input = [whole, last, start, whole, last, start];
        var handler = new ScanTextQueryHandler(new ScanTextQueryValidator(),
            [SyntheticEntityDetector.FromReadyFindings(input)]);
        ScanTextResult result = await handler.HandleAsync(new ScanTextQuery(new string('a', 1_000_000)), CancellationToken.None);
        Assert.Equal(ScanTextReference.Normalize(input), Assert.IsType<ScannedTextDto>(result.Value).Findings);
    }

    /// <summary>Проверяет, что все категории помещаются в младшие биты ключа смешанной выдачи.</summary>
    [Fact]
    public void ScanText_AllDeclaredCategories_FitMixedKey()
    {
        // Расширение набора категорий требует пересмотра раскладки до выпуска новой версии.
        Assert.All(Enum.GetValues<EntityCategory>(), category => Assert.InRange((int)category, 0, 3));
    }

    /// <summary>Сверяет выдачу и число обработанных частей при ограниченном числе исполнителей.</summary>
    [Theory]
    [InlineData(100_000, "worker")]
    [InlineData(250_000, "worker")]
    [InlineData(1_000_000, "worker")]
    [InlineData(250_000, "pool")]
    [InlineData(250_000, "arena")]
    [InlineData(250_000, "window-string")]
    [InlineData(250_000, "window-worker")]
    [InlineData(250_000, "window-pool")]
    [InlineData(250_000, "window-arena")]
    public async Task BatchStress_BoundedWorkers_FinishEveryFile(int chunkSize, string profile)
    {
        // Одно и то же содержимое при разных размерах чтения даёт одинаковый итог.
        ScanTextBatchStress.BatchResult result = await ScanTextBatchStress.RunAsync(7, 1, chunkSize, 2, profile, CancellationToken.None);
        Assert.Equal(7, result.Files);
        Assert.Equal(7_000_000 / chunkSize, result.Chunks);
        Assert.Equal(7_000, result.Findings);
        Assert.InRange(result.MaxActive, 1, 2);
    }

    /// <summary>Отменённая нагрузка не создаёт очередь и не начинает чтение.</summary>
    [Fact]
    public async Task BatchStress_AlreadyCanceled_StopsBeforeInput()
    {
        // До запуска не должно появиться ни одного рабочего задания.
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ScanTextBatchStress.RunAsync(1000, 100, 1_000_000, 4, "worker", source.Token));
    }

    /// <summary>Проверяет равенство значений и полных ошибок на границах координат и категорий.</summary>
    [Fact]
    public void InternalFactories_PublicContractMatchesIncludingErrors()
    {
        // Сравниваем успешные значения, порядок проверок и текст отказа.
        foreach ((long start, long length) in new (long, long)[] { (0, 1), (long.MaxValue - 1, 1), (-1, 0), (1, 0), (long.MaxValue, 1) })
        {
            bool valid = TextRange.TryCreate(start, length, out TextRange range, out OperationError? error);
            Result<TextRange, OperationError> result = TextRange.Create(start, length);
            if (valid)
            {
                Assert.Null(error);
                Assert.Equal(Assert.IsType<TextRange>(result.Value), range);
            }
            else
            {
                Assert.Equal(default, range);
                Assert.Equal(Assert.IsType<OperationError>(result.Value), error);
            }

            foreach (EntityCategory category in new[] { EntityCategory.Inn, (EntityCategory)99 })
            {
                bool accepted = Finding.TryCreate(range, category, out Finding finding, out OperationError? failure);
                Result<Finding, OperationError> expected = Finding.Create(range, category);
                if (accepted)
                {
                    Assert.Null(failure);
                    Assert.Equal(Assert.IsType<Finding>(expected.Value), finding);
                }
                else
                {
                    Assert.Equal(default, finding);
                    Assert.Equal(Assert.IsType<OperationError>(expected.Value), failure);
                }
            }
        }
    }

    /// <summary>Проверяет все способы владения буфером, повторное использование и сохранность прошлой выдачи.</summary>
    [Theory]
    [InlineData("public")]
    [InlineData("new")]
    [InlineData("pool")]
    [InlineData("arena")]
    [InlineData("worker")]
    [InlineData("window-string")]
    [InlineData("window-worker")]
    [InlineData("window-pool")]
    [InlineData("window-arena")]
    public void BatchWorker_SharedRulesAndBufferLifetime(string profile)
    {
        // После отказа на слишком коротком тексте тот же исполнитель должен оставаться пригодным.
        Finding[] input = ScanTextReference.CreateInput(1000, 90, "random");
        FindingDto[] expected = ScanTextReference.Normalize(input);
        using var worker = new ScanBatchWorker(input, 100_000, profile);
        byte[] source = new byte[100_000];
        Array.Fill(source, (byte)'A');
        ScannedTextDto output = worker.Scan(source, CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() => worker.Scan("a"u8, CancellationToken.None));
        Assert.Equal(expected, worker.Scan(source, CancellationToken.None).Findings);
        Assert.Equal(expected, output.Findings);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => worker.Scan(source, cancellation.Token));
        worker.Dispose();
        Assert.Throws<ObjectDisposedException>(() => worker.Scan(source, CancellationToken.None));
    }

    /// <summary>Проверяет границы символов и отсутствие удержания исходного окна.</summary>
    [Fact]
    public void Normalizer_RejectsSplitPairAndAcceptsWholeCharacter()
    {
        // Индексы проверяются в единицах кодировки строки, а не в байтах исходного файла.
        Finding split = PrimitiveInputs.CreateFinding(0, 1, EntityCategory.Phone);
        Finding whole = PrimitiveInputs.CreateFinding(0, 2, EntityCategory.Phone);
        var normalizer = new FindingNormalizer();
        Assert.Throws<InvalidOperationException>(() => normalizer.Append("😀", [split], CancellationToken.None));
        normalizer.Append("😀", [whole], CancellationToken.None);
        Assert.Equal(2, Assert.Single(normalizer.Finish(CancellationToken.None).Findings).Length);
    }

    /// <summary>Проверяет число уникальных маркеров, пересекающих границы файловых частей.</summary>
    [Theory]
    [InlineData("product", 3000)]
    [InlineData("edges", 3009)]
    public async Task ProductWindows_OverlappingParts_EmitEachMarkerOnce(string profile, int expected)
    {
        // Три документа, у каждого три внутренних стыка. На последнем крае дополнительного совпадения нет.
        ScanTextBatchStress.BatchResult result = await ScanTextBatchStress.RunAsync(
            3, 1, 250_000, 2, profile, CancellationToken.None);
        Assert.Equal(expected, result.Findings);
        Assert.Equal(12, result.Chunks);
    }
}

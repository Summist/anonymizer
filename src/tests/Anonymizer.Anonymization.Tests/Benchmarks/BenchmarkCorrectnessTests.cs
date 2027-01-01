using System.Text;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Benchmarks.Primitives;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Benchmarks;

/// <summary>
/// Проверяет сопоставимость входных данных стенда.
/// </summary>
public sealed class BenchmarkCorrectnessTests
{
    private const string InvalidBatchTextMessage = "Некорректное окно синтетического документа.";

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
        TextRange[] grouped = PrimitiveInputs.CreateFailureRanges(
            count,
            failurePercent,
            grouped: true);
        TextRange[] mixed = PrimitiveInputs.CreateFailureRanges(
            count,
            failurePercent,
            grouped: false);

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
        TextRange[] first = PrimitiveInputs.CreateFailureRanges(
            16_384,
            50,
            grouped: false);

        Assert.Equal(
            first,
            PrimitiveInputs.CreateFailureRanges(
            16_384,
            50,
            grouped: false));
        Assert.NotEqual(
            first,
            PrimitiveInputs.CreateFailureRanges(
            16_384,
            50,
            grouped: true));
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
    /// Проверяет, что подготовка замеров полного конвейера подтверждает политику и сверяет выдачу всех сценариев.
    /// </summary>
    [Fact]
    public void ScanTextPipeline_AllScenarios_MatchReference()
    {
        // Сборка реального конвейера и проверка выхода обоих режимов выполняются в GlobalSetup стенда.
        new ScanTextPipelineBenchmarks().Setup();
    }

    /// <summary>
    /// Проверяет, что оба стенда используют одинаковые свежие тексты, число детекторов и эталон для всех шести сценариев.
    /// </summary>
    [Fact]
    public void ScanTextBenchmarkPairs_UseEquivalentInputs()
    {
        // Обработчик и конвейер готовятся независимо, а третий каталог служит независимым контрольным эталоном.
        var handlerBenchmark = new ScanTextBenchmarks();
        handlerBenchmark.Setup();
        var pipelineBenchmark = new ScanTextPipelineBenchmarks();
        pipelineBenchmark.Setup();
        ScanTextBenchmarkInputs.Scenario[] reference = ScanTextBenchmarkInputs.CreateAll();
        ScanTextBenchmarkInputs.Scenario[] secondReference = ScanTextBenchmarkInputs.CreateAll();
        string[] names = ["short-0", "short-1", "full-0", "full-1", "full-100000", "full-3×1000"];
        int[] lengths = [23, 23, 1_000_000, 1_000_000, 1_000_000, 1_000_000];
        int[] findingCounts = [0, 1, 0, 1, 100_000, 3_000];
        int[] detectorCounts = [1, 1, 1, 1, 1, 3];

        Assert.Equal(
            names,
            reference.Select(scenario => scenario.Name));
        Assert.Equal(
            names,
            secondReference.Select(scenario => scenario.Name));

        for (int scenarioIndex = 0; scenarioIndex < reference.Length; scenarioIndex++)
        {
            ScanTextBenchmarkInputs.Scenario scenario = reference[scenarioIndex];
            ScanTextBenchmarkInputs.Scenario second = secondReference[scenarioIndex];

            Assert.Equal(names[scenarioIndex], scenario.Name);
            Assert.Equal(lengths[scenarioIndex], scenario.Text.Length);
            Assert.Equal(detectorCounts[scenarioIndex], scenario.DetectorFindings.Count);
            Assert.Equal(
                findingCounts[scenarioIndex],
                scenario.DetectorFindings.Sum(findings => findings.Count));

            // Два вызова каталога не делят сценарии и непустые массивы находок.
            Assert.NotSame(scenario, second);
            Assert.NotSame(scenario.DetectorFindings, second.DetectorFindings);

            for (int detectorIndex = 0; detectorIndex < scenario.DetectorFindings.Count; detectorIndex++)
            {
                IReadOnlyList<Finding> findings = scenario.DetectorFindings[detectorIndex];
                IReadOnlyList<Finding> otherFindings = second.DetectorFindings[detectorIndex];

                Assert.Equal(findings, otherFindings);

                if (findings.Count > 0)
                {
                    Assert.NotSame(findings, otherFindings);
                }
            }

            // Оба стенда получили тот же текст, число детекторов и независимо построенный эталон.
            ScanTextBenchmarks.PreparedScan handlerPair = handlerBenchmark.GetPairedScan(scenario.Name);
            ScanTextPipelineBenchmarks.PreparedPipeline pipelinePair = pipelineBenchmark.GetPairedPipeline(scenario.Name);

            Assert.Equal(scenario.Text, handlerPair.Query.Text);
            Assert.Equal(scenario.Text, pipelinePair.Query.Text);
            Assert.Equal(detectorCounts[scenarioIndex], handlerPair.DetectorCount);
            Assert.Equal(detectorCounts[scenarioIndex], pipelinePair.DetectorCount);

            FindingDto[] expected = ScanTextReference.Normalize(
                scenario.DetectorFindings.SelectMany(static findings => findings));

            Assert.Equal(expected, handlerPair.Expected);
            Assert.Equal(expected, pipelinePair.Expected);
            // Пустой эталон может быть общим неизменяемым Array.Empty; непустые массивы обязаны быть отдельными.
            if (expected.Length > 0)
            {
                Assert.NotSame(expected, handlerPair.Expected);
                Assert.NotSame(expected, pipelinePair.Expected);
                Assert.NotSame(handlerPair.Expected, pipelinePair.Expected);
            }
        }
    }

    /// <summary>
    /// Проверяет совпадение готовых и создающих выдач обработчика и полного конвейера по каждой тройке и порядку.
    /// </summary>
    /// <returns>Задача проверки всех шести парных сценариев.</returns>
    [Fact]
    public async Task ScanTextBenchmarkPairs_ReturnEquivalentFindings()
    {
        // Оба стенда собираются заново и получают собственные копии общих входов.
        var handlerBenchmark = new ScanTextBenchmarks();
        handlerBenchmark.Setup();
        var pipelineBenchmark = new ScanTextPipelineBenchmarks();
        pipelineBenchmark.Setup();
        ScanTextBenchmarkInputs.Scenario[] scenarios = ScanTextBenchmarkInputs.CreateAll();

        foreach (ScanTextBenchmarkInputs.Scenario scenario in scenarios)
        {
            ScanTextBenchmarks.PreparedScan handlerPair = handlerBenchmark.GetPairedScan(scenario.Name);
            ScanTextPipelineBenchmarks.PreparedPipeline pipelinePair = pipelineBenchmark.GetPairedPipeline(scenario.Name);

            // Готовый режим: сравниваем длину, позиции и все три поля каждой записи, а не только количество.
            ScannedTextDto handlerReady = await handlerPair.ReadyHandler.HandleAsync(
                handlerPair.Query,
                CancellationToken.None);
            ScannedTextDto pipelineReady = ScanTextPipelineBenchmarks.Execute(
                pipelinePair.ReadyPipeline,
                pipelinePair.Query);

            Assert.Equal(handlerReady.Findings.Count, pipelineReady.Findings.Count);

            for (int index = 0; index < handlerReady.Findings.Count; index++)
            {
                FindingDto expected = handlerReady.Findings[index];

                Assert.Equal(expected, pipelineReady.Findings[index]);
            }

            // Создающий режим проходит ту же полную сверку с учётом повторно созданных находок.
            ScannedTextDto handlerCreating = await handlerPair.CreatingHandler.HandleAsync(
                handlerPair.Query,
                CancellationToken.None);
            ScannedTextDto pipelineCreating = ScanTextPipelineBenchmarks.Execute(
                pipelinePair.CreatingPipeline,
                pipelinePair.Query);

            Assert.Equal(handlerCreating.Findings.Count, pipelineCreating.Findings.Count);

            for (int index = 0; index < handlerCreating.Findings.Count; index++)
            {
                FindingDto expected = handlerCreating.Findings[index];

                Assert.Equal(expected, pipelineCreating.Findings[index]);
            }
        }
    }

    /// <summary>
    /// Проверяет все готовые и создающие выдачи обработчика и конвейера против свежего независимого эталона.
    /// </summary>
    /// <returns>Задача проверки всех шести парных сценариев.</returns>
    [Fact]
    public async Task ScanTextBenchmarkPairs_MatchIndependentReference()
    {
        // Стенды и независимый каталог создают свои массивы, поэтому эталон не зависит от их подготовки.
        var handlerBenchmark = new ScanTextBenchmarks();
        handlerBenchmark.Setup();
        var pipelineBenchmark = new ScanTextPipelineBenchmarks();
        pipelineBenchmark.Setup();
        ScanTextBenchmarkInputs.Scenario[] reference = ScanTextBenchmarkInputs.CreateAll();

        foreach (ScanTextBenchmarkInputs.Scenario scenario in reference)
        {
            ScanTextBenchmarks.PreparedScan handlerPair = handlerBenchmark.GetPairedScan(scenario.Name);
            ScanTextPipelineBenchmarks.PreparedPipeline pipelinePair = pipelineBenchmark.GetPairedPipeline(scenario.Name);
            FindingDto[] expected = ScanTextReference.Normalize(
                scenario.DetectorFindings.SelectMany(static findings => findings));

            // Каждая ветвь обязана вернуть полный упорядоченный эталон: проверяются значения и порядок всех троек.
            ScannedTextDto handlerReady = await handlerPair.ReadyHandler.HandleAsync(
                handlerPair.Query,
                CancellationToken.None);

            Assert.Equal(expected, handlerReady.Findings);

            ScannedTextDto handlerCreating = await handlerPair.CreatingHandler.HandleAsync(
                handlerPair.Query,
                CancellationToken.None);

            Assert.Equal(expected, handlerCreating.Findings);

            ScannedTextDto pipelineReady = ScanTextPipelineBenchmarks.Execute(
                pipelinePair.ReadyPipeline,
                pipelinePair.Query);

            Assert.Equal(expected, pipelineReady.Findings);

            ScannedTextDto pipelineCreating = ScanTextPipelineBenchmarks.Execute(
                pipelinePair.CreatingPipeline,
                pipelinePair.Query);

            Assert.Equal(expected, pipelineCreating.Findings);
        }
    }

    /// <summary>
    /// Проверяет, что повторы не скрывают отличия по длине и категории даже при одновременных запросах.
    /// </summary>
    [Fact]
    public async Task ScanText_ConcurrentMixedDuplicates_PreservesDistinctOrderedFindings()
    {
        // Перемешиваем уникальные находки и точные копии, включая одинаковое начало.
        Finding first = PrimitiveInputs.CreateFinding(
            16,
            4,
            EntityCategory.Phone);
        Finding second = PrimitiveInputs.CreateFinding(
            16,
            4,
            EntityCategory.Email);
        Finding third = PrimitiveInputs.CreateFinding(
            16,
            6,
            EntityCategory.Phone);
        Finding last = PrimitiveInputs.CreateFinding(
            20,
            2,
            EntityCategory.Inn);
        Finding[] input = [last, third, second, first, third, last, first, second];
        FindingDto[] expected =
        [
            new(
                16,
                4,
                EntityCategory.Phone), new(
                16,
                4,
                EntityCategory.Email),
            new(
                16,
                6,
                EntityCategory.Phone), new(
                20,
                2,
                EntityCategory.Inn)
        ];

        // Один и тот же источник можно читать параллельно, менять его порядок нельзя.
        var handler = new ScanTextQueryHandler([SyntheticEntityDetector.FromReadyFindings(input)]);
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);
        await Parallel.ForAsync(
            0,
            32,
            async (_, token) =>
        {
            ScannedTextDto result = await handler.HandleAsync(
                query,
                token);

            Assert.Equal(expected, result.Findings);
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
                Finding[] input = ScanTextReference.CreateInput(
                    1000,
                    duplicates,
                    order);
                FindingDto[] expected = ScanTextReference.Normalize(input);

                Assert.Equal(1000 - 10 * duplicates, expected.Length);
                Assert.Equal(
                    expected,
                    ScanTextCandidateBenchmarks.Hash(
                    input,
                    false));
                Assert.Equal(
                    expected,
                    ScanTextCandidateBenchmarks.Hash(
                    input,
                    true));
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
        long completed = ScanTextThroughputProbe.Measure(
            2,
            50,
            () => Interlocked.Increment(ref calls),
            report: false,
            CancellationToken.None);

        Assert.True(completed > 0);
        Assert.Equal(calls, completed);

        // Уже отменённый запуск не должен выполнить ни одного дополнительного вызова.
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            ScanTextThroughputProbe.Measure(
                2,
                50,
                () => Interlocked.Increment(ref calls),
                report: false,
                source.Token));
        Assert.Equal(completed, calls);
    }

    /// <summary>
    /// Проверяет порядок и точные повторы на границе двух выдач при смене направления.
    /// </summary>
    [Theory]
    [InlineData("sorted", 0)]
    [InlineData("reverse", 50)]
    [InlineData("random", 90)]
    public async Task ScanText_MultipleDetectors_MatchesIndependentOrder(
        string order,
        int duplicates)
    {
        // Второй детектор повторяет всю первую выдачу в противоположном порядке.
        Finding[] input = ScanTextReference.CreateInput(
            10_000,
            duplicates,
            order);
        FindingDto[] expected = ScanTextReference.Normalize(input);
        var handler = new ScanTextQueryHandler(
            [SyntheticEntityDetector.FromReadyFindings(input), SyntheticEntityDetector.FromReadyFindings(input.Reverse().ToArray())]);

        // После объединения должны остаться только уникальные тройки в каноническом порядке.
        ScannedTextDto result = await handler.HandleAsync(
            new ScanTextQuery(PrimitiveInputs.ScanText),
            CancellationToken.None);

        Assert.Equal(expected, result.Findings);
    }

    /// <summary>
    /// Проверяет смешанную выдачу с повторами на разных размерах и порядках.
    /// </summary>
    [Theory]
    [InlineData(1_000, 99)]
    [InlineData(10_000, 90)]
    [InlineData(100_000, 90)]
    [InlineData(100_000, 0)]
    public async Task ScanText_ShuffledArrayAndList_MatchReference(
        int count,
        int duplicates)
    {
        // Один и тот же набор подаётся как массив и как список в другой перестановке.
        Finding[] input = ScanTextReference.CreateInput(
            count,
            duplicates,
            "random");
        FindingDto[] expected = ScanTextReference.Normalize(input);
        new Random(42).Shuffle(input);

        foreach (IReadOnlyList<Finding> values in new IReadOnlyList<Finding>[] { input, input.ToList() })
        {
            var handler = new ScanTextQueryHandler([SyntheticEntityDetector.FromReadyFindings(values)]);
            ScannedTextDto result = await handler.HandleAsync(
                new ScanTextQuery(PrimitiveInputs.ScanText),
                CancellationToken.None);

            Assert.Equal(expected, result.Findings);
        }
    }

    /// <summary>
    /// Проверяет смешанную выдачу с максимальной длиной и крайними координатами.
    /// </summary>
    [Fact]
    public async Task ScanText_MixedBoundaryCoordinates_RoundTripAllFields()
    {
        // Меняем направление и повторяем находки по обе стороны перехода.
        Finding whole = PrimitiveInputs.CreateFinding(
            0,
            1_000_000,
            EntityCategory.Inn);
        Finding last = PrimitiveInputs.CreateFinding(
            999_999,
            1,
            EntityCategory.Email);
        Finding start = PrimitiveInputs.CreateFinding(
            0,
            1_000_000,
            EntityCategory.Phone);
        Finding[] input = [whole, last, start, whole, last, start];
        var handler = new ScanTextQueryHandler([SyntheticEntityDetector.FromReadyFindings(input)]);
        ScannedTextDto result = await handler.HandleAsync(
            new ScanTextQuery(new string(
                'a',
                1_000_000)),
            CancellationToken.None);

        Assert.Equal(ScanTextReference.Normalize(input), result.Findings);
    }

    /// <summary>
    /// Проверяет точность смешанной выдачи для расширенного набора категорий.
    /// </summary>
    [Fact]
    public async Task ScanText_AllDeclaredCategories_PreservesDistinctFindings()
    {
        EntityCategory[] categories = Enum.GetValues<EntityCategory>();
        Assert.Equal(23, categories.Length);

        Finding[] input = categories
            .Reverse()
            .SelectMany(category => new[]
            {
                PrimitiveInputs.CreateFinding(2, 1, category),
                PrimitiveInputs.CreateFinding(0, 3, category),
                PrimitiveInputs.CreateFinding(2, 1, category)
            })
            .ToArray();

        var handler = new ScanTextQueryHandler([SyntheticEntityDetector.FromReadyFindings(input)]);

        ScannedTextDto result = await handler.HandleAsync(
            new ScanTextQuery("abc"),
            CancellationToken.None);

        Assert.Equal(ScanTextReference.Normalize(input), result.Findings);
        Assert.Equal(46, result.Findings.Count);
    }

    /// <summary>
    /// Сверяет выдачу и число обработанных частей при ограниченном числе исполнителей.
    /// </summary>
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
    public async Task BatchStress_BoundedWorkers_FinishEveryFile(
        int chunkSize,
        string profile)
    {
        // Одно и то же содержимое при разных размерах чтения даёт одинаковый итог.
        ScanTextBatchStress.BatchResult result = await ScanTextBatchStress.RunAsync(
            7,
            1,
            chunkSize,
            2,
            profile,
            CancellationToken.None);

        Assert.Equal(7, result.Files);
        Assert.Equal(7_000_000 / chunkSize, result.Chunks);
        Assert.Equal(7_000, result.Findings);
        Assert.InRange(result.MaxActive, 1, 2);
    }

    /// <summary>
    /// Отменённая нагрузка не создаёт очередь и не начинает чтение.
    /// </summary>
    [Fact]
    public async Task BatchStress_AlreadyCanceled_StopsBeforeInput()
    {
        // До запуска не должно появиться ни одного рабочего задания.
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ScanTextBatchStress.RunAsync(
                1000,
                100,
                1_000_000,
                4,
                "worker",
                source.Token));
    }

    /// <summary>
    /// Проверяет равенство значений и полных ошибок на границах координат и категорий.
    /// </summary>
    [Fact]
    public void InternalFactories_PublicContractMatchesIncludingErrors()
    {
        // Сравниваем успешные значения, порядок проверок и текст отказа.
        foreach ((long start, long length) in new (long, long)[] { (0, 1), (long.MaxValue - 1, 1), (-1, 0), (1, 0), (long.MaxValue, 1) })
        {
            bool valid = TextRange.TryCreate(
                start,
                length,
                out TextRange range,
                out OperationError? error);
            Result<TextRange, OperationError> result = TextRange.Create(
                start,
                length);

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
                bool accepted = Finding.TryCreate(
                    range,
                    category,
                    out Finding finding,
                    out OperationError? failure);
                Result<Finding, OperationError> expected = Finding.Create(
                    range,
                    category);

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

    /// <summary>
    /// Проверяет все способы владения буфером, повторное использование и сохранность прошлой выдачи.
    /// </summary>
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
        Finding[] input = ScanTextReference.CreateInput(
            1000,
            90,
            "random");
        FindingDto[] expected = ScanTextReference.Normalize(input);
        using var worker = new ScanBatchWorker(
            input,
            100_000,
            profile);
        byte[] source = new byte[100_000];
        Array.Fill(
            source,
            (byte)'A');
        ScannedTextDto output = worker.Scan(
            source,
            CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() => worker.Scan(
            "a"u8,
            CancellationToken.None));
        Assert.Equal(
            expected,
            worker.Scan(
            source,
            CancellationToken.None).Findings);
        Assert.Equal(expected, output.Findings);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => worker.Scan(
            source,
            cancellation.Token));

        worker.Dispose();

        Assert.Throws<ObjectDisposedException>(() => worker.Scan(
            source,
            CancellationToken.None));
    }

    /// <summary>
    /// Возвращает девять профилей <see cref="ScanBatchWorker"/> для проверок единой валидации текста.
    /// </summary>
    /// <returns>Новый массив аргументов теории на каждый профиль.</returns>
    public static IEnumerable<object[]> BatchProfiles()
    {
        // Каждый элемент создаётся отдельным литералом массива, чтобы не отдавать xUnit общий изменяемый массив.
        yield return ["public"];
        yield return ["new"];
        yield return ["pool"];
        yield return ["arena"];
        yield return ["worker"];
        yield return ["window-string"];
        yield return ["window-worker"];
        yield return ["window-pool"];
        yield return ["window-arena"];
    }

    /// <summary>
    /// Проверяет, что все девять профилей отклоняют пустой текст до работы с диапазонами и буферами находок.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_EmptyText_RejectsAllProfiles(string profile)
    {
        // Пустые находки исключают доменный отказ диапазона, поэтому причина отказа — только пустой текст.
        using var worker = new ScanBatchWorker(
            Array.Empty<Finding>(),
            capacity: 1,
            profile);
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => worker.Scan(
                ReadOnlySpan<byte>.Empty,
                CancellationToken.None));

        Assert.Equal(InvalidBatchTextMessage, exception.Message);
    }

    /// <summary>
    /// Проверяет, что все девять профилей отклоняют строку только из пробельных символов, не раскрывая её.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_WhitespaceText_RejectsAllProfiles(string profile)
    {
        // Валидная находка лежит внутри пробельной строки и не должна быть причиной отказа.
        const string whitespace = " \t\r\n";
        byte[] source = Encoding.ASCII.GetBytes(whitespace);
        Finding[] input = [PrimitiveInputs.CreateFinding(
            0L,
            1L,
            EntityCategory.Phone)];
        using var worker = new ScanBatchWorker(
            input,
            capacity: source.Length,
            profile);
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => worker.Scan(
                source,
                CancellationToken.None));

        Assert.Equal(InvalidBatchTextMessage, exception.Message);
        Assert.DoesNotContain(whitespace, exception.Message);
    }

    /// <summary>
    /// Проверяет, что все девять профилей отклоняют текст длиннее 1 000 000 единиц UTF-16 до аренды буферов.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_TextAboveLimit_RejectsAllProfiles(string profile)
    {
        // Маркер и валидная находка внутри допустимой части входа не должны попасть в безопасное сообщение.
        const string marker = "BATCH-TEXT-MARKER";
        const int tooLongLength = 1_000_001;
        string oversizedText = marker + new string(
            'x',
            tooLongLength - marker.Length);
        byte[] source = Encoding.ASCII.GetBytes(oversizedText);
        Finding[] input = [PrimitiveInputs.CreateFinding(
            16L,
            4L,
            EntityCategory.Phone)];

        // Ёмкость достаточна для window-worker, поэтому отказ обязан быть именно проверкой текста.
        using var worker = new ScanBatchWorker(
            input,
            capacity: source.Length,
            profile);
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => worker.Scan(
                source,
                CancellationToken.None));

        Assert.Equal(InvalidBatchTextMessage, exception.Message);
        Assert.DoesNotContain(marker, exception.Message);
        Assert.DoesNotContain(oversizedText, exception.Message);
    }

    /// <summary>
    /// Проверяет, что все девять профилей принимают текст ровно на верхней границе 1 000 000 единиц UTF-16.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_TextAtLimit_AcceptsAllProfiles(string profile)
    {
        // Один допустимый диапазон внутри предельного ASCII-текста даёт один ожидаемый DTO во всех профилях.
        string atLimitText = new string(
            'a',
            1_000_000);
        byte[] source = Encoding.ASCII.GetBytes(atLimitText);
        Finding[] input = [PrimitiveInputs.CreateFinding(
            16L,
            4L,
            EntityCategory.Phone)];
        FindingDto[] expected = ScanTextReference.Normalize(input);

        // Особенно важно дать достаточную ёмкость window-worker: исполнитель декодирует весь предельный текст.
        using var worker = new ScanBatchWorker(
            input,
            capacity: source.Length,
            profile);
        ScannedTextDto output = worker.Scan(
            source,
            CancellationToken.None);

        Assert.Equal(expected, output.Findings);
    }

    /// <summary>
    /// Проверяет, что все девять профилей дают одинаковый упорядоченный эталон на допустимом непустом тексте.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_ValidText_ReturnsEquivalentResultsForAllProfiles(string profile)
    {
        // Случайная выдача с повторами проверяет сортировку, дедупликацию и оба способа декодирования.
        string validText = new string(
            'A',
            100_000);
        byte[] source = Encoding.ASCII.GetBytes(validText);
        Finding[] input = ScanTextReference.CreateInput(
            1_000,
            90,
            "random");
        FindingDto[] expected = ScanTextReference.Normalize(input);
        using var worker = new ScanBatchWorker(
            input,
            capacity: source.Length,
            profile);
        ScannedTextDto output = worker.Scan(
            source,
            CancellationToken.None);

        Assert.Equal(expected, output.Findings);
    }

    /// <summary>
    /// Проверяет, что после отказов проверки текста исполнитель снова работает, а прежний DTO не меняется.
    /// </summary>
    /// <param name="profile">Имя проверяемого профиля стенда.</param>
    [Theory]
    [MemberData(nameof(BatchProfiles))]
    public void BatchWorker_AfterValidationFailure_RemainsReusable(string profile)
    {
        // Короткий валидный ASCII-текст содержит находку [1,5); пробельный текст той же длины тоже заключает её внутри.
        const string validText = "abcdefghij";
        byte[] validSource = Encoding.ASCII.GetBytes(validText);
        byte[] whitespaceSource = Encoding.ASCII.GetBytes(new string(
            ' ',
            validText.Length));
        Finding[] input = [PrimitiveInputs.CreateFinding(
            1L,
            4L,
            EntityCategory.Phone)];
        FindingDto[] expected = ScanTextReference.Normalize(input);
        using var worker = new ScanBatchWorker(
            input,
            capacity: validSource.Length,
            profile);

        // Сохраняем независимую копию первой выдачи, чтобы заметить её изменение последующими вызовами.
        ScannedTextDto before = worker.Scan(
            validSource,
            CancellationToken.None);
        FindingDto[] beforeFindings = before.Findings.ToArray();

        Assert.Equal(expected, before.Findings);

        // Пустой и пробельный входы отклоняются единым безопасным сообщением до нормализации находки.
        InvalidOperationException emptyFailure = Assert.Throws<InvalidOperationException>(
            () => worker.Scan(
                ReadOnlySpan<byte>.Empty,
                CancellationToken.None));

        Assert.Equal(InvalidBatchTextMessage, emptyFailure.Message);
        Assert.DoesNotContain(validText, emptyFailure.Message);

        InvalidOperationException whitespaceFailure = Assert.Throws<InvalidOperationException>(
            () => worker.Scan(
                whitespaceSource,
                CancellationToken.None));

        Assert.Equal(InvalidBatchTextMessage, whitespaceFailure.Message);
        Assert.DoesNotContain(validText, whitespaceFailure.Message);

        // После отказов тот же исполнитель возвращает новую независимую выдачу, не затрагивая старый DTO.
        ScannedTextDto after = worker.Scan(
            validSource,
            CancellationToken.None);

        Assert.Equal(expected, after.Findings);
        Assert.NotSame(before, after);
        Assert.NotSame(before.Findings, after.Findings);
        Assert.Equal(beforeFindings, before.Findings);
        Assert.Equal(beforeFindings, after.Findings);

        // Предотменённый вызов не очищает ранее выданный DTO, а следующий валидный вызов снова успешен.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => worker.Scan(
            validSource,
            cancellation.Token));
        Assert.Equal(beforeFindings, before.Findings);
        Assert.Equal(
            expected,
            worker.Scan(
            validSource,
            CancellationToken.None).Findings);
    }

    /// <summary>
    /// Проверяет границы символов и отсутствие удержания исходного окна.
    /// </summary>
    [Fact]
    public void Normalizer_RejectsSplitPairAndAcceptsWholeCharacter()
    {
        // Индексы проверяются в единицах кодировки строки, а не в байтах исходного файла.
        Finding split = PrimitiveInputs.CreateFinding(
            0,
            1,
            EntityCategory.Phone);
        Finding whole = PrimitiveInputs.CreateFinding(
            0,
            2,
            EntityCategory.Phone);
        var normalizer = new FindingNormalizer();

        Assert.Throws<InvalidOperationException>(() => normalizer.Append(
            "😀",
            [split],
            CancellationToken.None));

        normalizer.Append(
            "😀",
            [whole],
            CancellationToken.None);

        Assert.Equal(2, Assert.Single(normalizer.Finish(CancellationToken.None).Findings).Length);
    }

    /// <summary>
    /// Проверяет число уникальных маркеров, пересекающих границы файловых частей.
    /// </summary>
    [Theory]
    [InlineData("product", 3000)]
    [InlineData("edges", 3009)]
    public async Task ProductWindows_OverlappingParts_EmitEachMarkerOnce(
        string profile,
        int expected)
    {
        // Три документа, у каждого три внутренних стыка. На последнем крае дополнительного совпадения нет.
        ScanTextBatchStress.BatchResult result = await ScanTextBatchStress.RunAsync(
            3,
            1,
            250_000,
            2,
            profile,
            CancellationToken.None);

        Assert.Equal(expected, result.Findings);
        Assert.Equal(12, result.Chunks);
    }
}

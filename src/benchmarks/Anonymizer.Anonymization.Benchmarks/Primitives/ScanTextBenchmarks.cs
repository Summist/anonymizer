using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Измеряет реальный <see cref="ScanTextQueryHandler"/> в режимах готовых и заново создаваемых находок.
/// </summary>
/// <remarks>
/// Синтетический детектор не ищет персональные данные: он возвращает подготовленные находки либо вызывает<br/>
/// доменные фабрики для подготовленных координат внутри DetectAsync. Оба режима дают одинаковый список DTO,<br/>
/// что проверяется вне измерения. Измеряемый вызов включает только работу обработчика и создание DTO:<br/>
/// авторизация, валидация и внешний Result измеряются отдельно в <see cref="ScanTextPipelineBenchmarks"/>.
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 12, launchCount: 1)]
public class ScanTextBenchmarks
{
    private readonly Dictionary<int, PreparedScan> _dense = new Dictionary<int, PreparedScan>();
    private readonly Dictionary<int, PreparedScan> _threeDetectors = new Dictionary<int, PreparedScan>();
    private readonly Dictionary<string, PreparedScan> _paired = new Dictionary<string, PreparedScan>(StringComparer.Ordinal);
    private PreparedScan _duplicates = null!;
    private PreparedScan _sameStart = null!;
    private PreparedScan _overlaps = null!;
    private PreparedScan _reverse = null!;

    /// <summary>
    /// Готовит детекторы, запросы и обработчики всех сценариев и сверяет выдачу двух режимов.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Сначала проверяются модели стенда, затем реальные сценарии обработчика.
        PrimitiveEquivalence.EnsureEquivalent();

        // Повторная подготовка того же экземпляра начинает коллекции сценариев заново.
        _dense.Clear();
        _threeDetectors.Clear();
        _paired.Clear();

        // Шесть общих пар обработчиков и конвейера получают независимые копии входов из каталога.
        foreach (ScanTextBenchmarkInputs.Scenario scenario in ScanTextBenchmarkInputs.CreateAll())
        {
            _paired.Add(
                scenario.Name,
                PrepareScenario(scenario));
        }

        // Дополнительные исторические плотные нагрузки на тысячу и шестнадцать тысяч находок остаются на месте.
        int[] denseCounts = [1_000, 16_384];

        for (int i = 0; i < denseCounts.Length; i++)
        {
            int count = denseCounts[i];
            var segment = new ArraySegment<Finding>(
                PrimitiveInputs.DenseFindings,
                0,
                count);
            _dense.Add(
                count,
                PreparePair(
                    $"dense-{count}",
                    segment,
                    expectedCount: count));
        }

        // Половина повторов перемешана с уникальными находками; в выдаче остаётся половина.
        _duplicates = PreparePair(
            "duplicates-50",
            CreateDuplicates(),
            expectedCount: 8_192);

        // Одинаковое начало с разными длинами и категориями проверяет сортировку и отсутствие ложной дедупликации.
        _sameStart = PreparePair(
            "same-start-categories",
            CreateSameStartFindings(),
            expectedCount: 16_384);

        // Пересекающиеся диапазоны сохраняются и не сливаются.
        _overlaps = PreparePair(
            "overlaps",
            CreateOverlappingFindings(),
            expectedCount: 16_384);

        // Обратный порядок входа должен дать тот же упорядоченный результат.
        _reverse = PreparePair(
            "reverse",
            CreateReversedFindings(),
            expectedCount: 16_384);

        // Дополнительная трёхдетекторная нагрузка на шестнадцать тысяч находок каждого детектора остаётся на месте.
        int[] multiCounts = [16_384];

        for (int i = 0; i < multiCounts.Length; i++)
        {
            int count = multiCounts[i];
            _threeDetectors.Add(
                count,
                PrepareThreeDetectors(count));
        }
    }

    /// <summary>
    /// Сканирует полный текст длиной 1 000 000 единиц UTF-16 с готовым пустым списком находок.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Empty()
    {
        // Готовый детектор полного текста возвращает пустой список, созданный вне измерения.
        return Execute(
            _paired["full-0"].ReadyHandler,
            _paired["full-0"].Query);
    }

    /// <summary>
    /// Сканирует полный текст длиной 1 000 000 единиц UTF-16 с созданием пустого списка находок в детекторе.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Empty()
    {
        // Создающий детектор полного текста проходит свою ветку вызова, но не создаёт находок.
        return Execute(
            _paired["full-0"].CreatingHandler,
            _paired["full-0"].Query);
    }

    /// <summary>
    /// Сканирует полный текст длиной 1 000 000 единиц UTF-16 с одной готовой находкой.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Single()
    {
        // Единственная находка полного текста проходит все стадии проверки диапазона, нормализации и преобразования в DTO.
        return Execute(
            _paired["full-1"].ReadyHandler,
            _paired["full-1"].Query);
    }

    /// <summary>
    /// Сканирует полный текст длиной 1 000 000 единиц UTF-16 с созданием одной находки в детекторе.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Single()
    {
        // К обработчику добавляется стоимость двух доменных фабрик внутри измеряемого вызова.
        return Execute(
            _paired["full-1"].CreatingHandler,
            _paired["full-1"].Query);
    }

    /// <summary>
    /// Сканирует короткий текст с готовым пустым списком находок.
    /// </summary>
    /// <returns>Результат сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Short_Empty()
    {
        // Короткий текст и пустой готовый список показывают фиксированную стоимость бизнес-обработчика.
        return Execute(
            _paired["short-0"].ReadyHandler,
            _paired["short-0"].Query);
    }

    /// <summary>
    /// Сканирует короткий текст с создающим детектором и пустым набором находок.
    /// </summary>
    /// <returns>Результат сканирования без находок.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Short_Empty()
    {
        // Для нуля находок создающий детектор возвращает пустую выдачу без построения массива находок.
        return Execute(
            _paired["short-0"].CreatingHandler,
            _paired["short-0"].Query);
    }

    /// <summary>
    /// Сканирует короткий текст с одной готовой находкой.
    /// </summary>
    /// <returns>Результат сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Short_Single()
    {
        // Единственная находка на коротком тексте проходит бизнес-обработчик без создания новых находок.
        return Execute(
            _paired["short-1"].ReadyHandler,
            _paired["short-1"].Query);
    }

    /// <summary>
    /// Сканирует короткий текст с одной находкой, создаваемой детектором при каждом вызове.
    /// </summary>
    /// <returns>Результат сканирования с одной находкой.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Short_Single()
    {
        // Стоимость доменных фабрик единственной находки входит в измеряемый вызов.
        return Execute(
            _paired["short-1"].CreatingHandler,
            _paired["short-1"].Query);
    }

    /// <summary>
    /// Сканирует плотный набор готовых находок одного детектора.
    /// </summary>
    /// <param name="count">Число находок: 1 000, 16 384 или 100 000.</param>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(100_000)]
    public ScannedTextDto Scan_Ready_Dense(int count)
    {
        // Стотысячная пара берётся из общего каталога, остальные исторические размеры — из прежних массивов.
        PreparedScan prepared = count == PrimitiveInputs.DenseFindingCount
            ? _paired["full-100000"]
            : _dense[count];

        return Execute(
            prepared.ReadyHandler,
            prepared.Query);
    }

    /// <summary>
    /// Сканирует плотный набор находок, создаваемых в детекторе при каждом вызове.
    /// </summary>
    /// <param name="count">Число находок: 1 000, 16 384 или 100 000.</param>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(100_000)]
    public ScannedTextDto Scan_Creating_Dense(int count)
    {
        // Стотысячный создающий детектор берётся из общего каталога, остальные исторические размеры остаются прежними.
        PreparedScan prepared = count == PrimitiveInputs.DenseFindingCount
            ? _paired["full-100000"]
            : _dense[count];

        return Execute(
            prepared.CreatingHandler,
            prepared.Query);
    }

    /// <summary>
    /// Сканирует набор, в котором половина входных находок является точными повторами.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Duplicates50()
    {
        // Во входе 16 384 находки, из которых 8 192 являются повторами.
        return Execute(
            _duplicates.ReadyHandler,
            _duplicates.Query);
    }

    /// <summary>
    /// Сканирует набор с повторами, создаваемыми детектором заново.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Duplicates50()
    {
        // Создаются все 16 384 входа, после чего обработчик оставляет 8 192 уникальных.
        return Execute(
            _duplicates.CreatingHandler,
            _duplicates.Query);
    }

    /// <summary>
    /// Сканирует готовые находки с одинаковым началом, разными длинами и категориями.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_SameStartAndCategories()
    {
        // Дедупликация не должна удалять разные категории или длины на общем диапазоне.
        return Execute(
            _sameStart.ReadyHandler,
            _sameStart.Query);
    }

    /// <summary>
    /// Сканирует создаваемые находки с одинаковым началом и разными категориями.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_SameStartAndCategories()
    {
        // Все 16 384 различные тройки создаются заново и остаются в выдаче.
        return Execute(
            _sameStart.CreatingHandler,
            _sameStart.Query);
    }

    /// <summary>
    /// Сканирует готовые пересекающиеся находки.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_Overlaps()
    {
        // Пересечения сохраняются как отдельные гипотезы и сортируются без слияния.
        return Execute(
            _overlaps.ReadyHandler,
            _overlaps.Query);
    }

    /// <summary>
    /// Сканирует пересекающиеся находки, создаваемые детектором заново.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_Overlaps()
    {
        // Создание 16 384 пересекающихся входов входит в измеряемую стоимость.
        return Execute(
            _overlaps.CreatingHandler,
            _overlaps.Query);
    }

    /// <summary>
    /// Сканирует готовые находки в обратном порядке.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Ready_ReverseOrder()
    {
        // Обратный вход проверяет детерминированную сортировку по началу, длине и категории.
        return Execute(
            _reverse.ReadyHandler,
            _reverse.Query);
    }

    /// <summary>
    /// Сканирует создаваемые находки в обратном порядке.
    /// </summary>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    public ScannedTextDto Scan_Creating_ReverseOrder()
    {
        // Создание находок в обратном порядке не должно менять итоговый список DTO.
        return Execute(
            _reverse.CreatingHandler,
            _reverse.Query);
    }

    /// <summary>
    /// Сканирует готовые находки трёх последовательных детекторов.
    /// </summary>
    /// <param name="count">Число находок каждого детектора: 1 000 или 16 384.</param>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    public ScannedTextDto Scan_Ready_ThreeDetectors(int count)
    {
        // Тысяча находок на детектор берётся из общего каталога, исторический размер 16 384 остаётся прежним.
        PreparedScan prepared = count == 1_000
            ? _paired["full-3×1000"]
            : _threeDetectors[count];

        return Execute(
            prepared.ReadyHandler,
            prepared.Query);
    }

    /// <summary>
    /// Сканирует находки, создаваемые тремя последовательными детекторами.
    /// </summary>
    /// <param name="count">Число находок каждого детектора: 1 000 или 16 384.</param>
    /// <returns>Результат сканирования без повторного обхода.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    public ScannedTextDto Scan_Creating_ThreeDetectors(int count)
    {
        // Создающая тройка по тысяче находок берётся из общего каталога, исторический размер остаётся прежним.
        PreparedScan prepared = count == 1_000
            ? _paired["full-3×1000"]
            : _threeDetectors[count];

        return Execute(
            prepared.CreatingHandler,
            prepared.Query);
    }

    /// <summary>
    /// Возвращает подготовленную пару обработчиков общего каталога по каноническому имени сценария.
    /// </summary>
    /// <param name="name">Каноническое имя сценария из <see cref="ScanTextBenchmarkInputs.CreateAll"/>.</param>
    /// <returns>Подготовленная пара с эталоном и числом детекторов.</returns>
    /// <exception cref="KeyNotFoundException">Сценарий с таким именем не готовился текущим экземпляром стенда.</exception>
    internal PreparedScan GetPairedScan(string name)
    {
        // Возвращаем подготовленную пару без копирования: тесты только читают её входы и эталон.
        return _paired[name];
    }

    /// <summary>
    /// Вызывает бизнес-обработчик и возвращает созданный им DTO.
    /// </summary>
    /// <param name="handler">Подготовленный обработчик сканирования.</param>
    /// <param name="query">Подготовленный запрос.</param>
    /// <param name="token">Сигнал отмены операции.</param>
    /// <returns>DTO сканирования, созданный обработчиком.</returns>
    internal static ScannedTextDto Execute(
        ScanTextQueryHandler handler,
        ScanTextQuery query,
        CancellationToken token = default)
    {
        // Ожидание завершения обязательно: иначе измерялась бы только постановка задачи.
        return handler.HandleAsync(
            query,
            token).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Готовит пару режимов одного детектора и проверяет совпадение их полной выдачи.
    /// </summary>
    /// <param name="caseName">Безопасное имя сценария для диагностики.</param>
    /// <param name="readyFindings">Подготовленные находки в порядке входного списка.</param>
    /// <param name="expectedCount">Ожидаемое число уникальных находок после обработки.</param>
    /// <returns>Пара обработчиков, общий запрос, независимый эталон и число детекторов.</returns>
    internal static PreparedScan PreparePair(
        string caseName,
        IReadOnlyList<Finding> readyFindings,
        int expectedCount)
    {
        // Числовые координаты извлекаются из тех же находок вне измерения для режима создания.
        ExtractCoordinates(
            readyFindings,
            out long[] starts,
            out long[] lengths,
            out EntityCategory[] categories);
        var readyDetector = SyntheticEntityDetector.FromReadyFindings(readyFindings);
        var creatingDetector = SyntheticEntityDetector.FromCoordinates(
            starts,
            lengths,
            categories,
            readyFindings.Count);
        var readyHandler = new ScanTextQueryHandler([readyDetector]);
        var creatingHandler = new ScanTextQueryHandler([creatingDetector]);
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);

        // Полная выдача двух режимов сравнивается до измерения, включая порядок и каждую тройку полей.
        ScannedTextDto readyOutput = Execute(
            readyHandler,
            query);
        ScannedTextDto creatingOutput = Execute(
            creatingHandler,
            query);
        EnsureOutput(
            caseName,
            readyOutput,
            expectedCount);
        EnsureOutput(
            $"{caseName}-creating",
            creatingOutput,
            expectedCount);
        ScanTextReference.Verify(
            caseName,
            readyFindings,
            readyOutput,
            creatingOutput);
        FindingDto[] expected = ScanTextReference.Normalize(readyFindings);

        return new PreparedScan(
            readyHandler,
            creatingHandler,
            query,
            expected,
            detectorCount: 1);
    }

    /// <summary>
    /// Готовит пару обработчиков для сценария общего каталога и сверяет обе выдачи с независимым эталоном.
    /// </summary>
    /// <param name="scenario">Свежий сценарий из <see cref="ScanTextBenchmarkInputs.CreateAll"/>.</param>
    /// <returns>Пара обработчиков, общий запрос, эталон и число детекторов сценария.</returns>
    /// <exception cref="InvalidOperationException">Готовая или создающая выдача расходится с эталоном.</exception>
    private static PreparedScan PrepareScenario(ScanTextBenchmarkInputs.Scenario scenario)
    {
        // Каждый режим получает собственные детекторы, построенные из одних и тех же входов сценария.
        var readyHandler = new ScanTextQueryHandler(scenario.CreateReadyDetectors());
        var creatingHandler = new ScanTextQueryHandler(scenario.CreateCreatingDetectors());
        var query = new ScanTextQuery(scenario.Text);

        // Эталон строится независимо по всем находкам всех детекторов без участия нормализатора.
        FindingDto[] expected = ScanTextReference.Normalize(
            scenario.DetectorFindings.SelectMany(static findings => findings));
        ScannedTextDto readyOutput = Execute(
            readyHandler,
            query);
        ScannedTextDto creatingOutput = Execute(
            creatingHandler,
            query);

        if (!expected.SequenceEqual(readyOutput.Findings) || !expected.SequenceEqual(creatingOutput.Findings))
        {
            throw new InvalidOperationException($"Выдача сценария {scenario.Name} расходится с эталоном.");
        }

        return new PreparedScan(
            readyHandler,
            creatingHandler,
            query,
            expected,
            scenario.DetectorFindings.Count);
    }

    /// <summary>
    /// Готовит тройку последовательных детекторов и проверяет совпадение выдачи двух режимов.
    /// </summary>
    /// <param name="count">Число находок каждого детектора.</param>
    /// <returns>Пара обработчиков с тремя детекторами, общий запрос, эталон и число детекторов.</returns>
    private static PreparedScan PrepareThreeDetectors(int count)
    {
        // Каждый детектор получает собственные координаты, чтобы результаты не совпадали как дубликаты.
        var combined = new List<Finding>(count * 3);
        var readyDetectors = new IEntityDetector[3];
        var creatingDetectors = new IEntityDetector[3];

        for (int detectorIndex = 0; detectorIndex < 3; detectorIndex++)
        {
            var findings = new Finding[count];
            long firstStart = 16L + detectorIndex * count * 10L;

            for (int i = 0; i < count; i++)
            {
                // Категории циклически различаются, а начала образуют непрерывную непересекающуюся серию.
                EntityCategory category = ((detectorIndex + i) % 3) switch
                {
                    0 => EntityCategory.Phone,
                    1 => EntityCategory.Email,
                    _ => EntityCategory.Inn
                };
                findings[i] = PrimitiveInputs.CreateFinding(
                    firstStart + i * 10L,
                    4L,
                    category);
            }

            // Для режима создания извлекаются заранее вычисленные координаты этого же списка.
            combined.AddRange(findings);
            ExtractCoordinates(
                findings,
                out long[] starts,
                out long[] lengths,
                out EntityCategory[] categories);
            readyDetectors[detectorIndex] = SyntheticEntityDetector.FromReadyFindings(findings);
            creatingDetectors[detectorIndex] = SyntheticEntityDetector.FromCoordinates(
                starts,
                lengths,
                categories,
                count);
        }

        // Обработчик получает три детектора в фиксированном порядке.
        var readyHandler = new ScanTextQueryHandler(readyDetectors);
        var creatingHandler = new ScanTextQueryHandler(creatingDetectors);
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);
        ScannedTextDto readyOutput = Execute(
            readyHandler,
            query);
        ScannedTextDto creatingOutput = Execute(
            creatingHandler,
            query);
        string caseName = $"three-detectors-{count}";
        int expectedCount = count * 3;
        EnsureOutput(
            caseName,
            readyOutput,
            expectedCount);
        EnsureOutput(
            $"{caseName}-creating",
            creatingOutput,
            expectedCount);
        ScanTextReference.Verify(
            caseName,
            combined,
            readyOutput,
            creatingOutput);
        FindingDto[] expected = ScanTextReference.Normalize(combined);

        return new PreparedScan(
            readyHandler,
            creatingHandler,
            query,
            expected,
            detectorCount: 3);
    }

    /// <summary>
    /// Извлекает из находок числовые массивы для повторного создания тех же значений детектором.
    /// </summary>
    /// <param name="findings">Подготовленные доменные находки.</param>
    /// <param name="starts">Полученные начала диапазонов.</param>
    /// <param name="lengths">Полученные длины диапазонов.</param>
    /// <param name="categories">Полученные категории.</param>
    internal static void ExtractCoordinates(
        IReadOnlyList<Finding> findings,
        out long[] starts,
        out long[] lengths,
        out EntityCategory[] categories)
    {
        // Массивы создаются только в подготовке и затем передаются синтетическому детектору.
        starts = new long[findings.Count];
        lengths = new long[findings.Count];
        categories = new EntityCategory[findings.Count];

        for (int i = 0; i < findings.Count; i++)
        {
            Finding finding = findings[i];
            starts[i] = finding.Range.Start;
            lengths[i] = finding.Range.Length;
            categories[i] = finding.Category;
        }
    }

    /// <summary>
    /// Проверяет ожидаемое число находок после нормализации.
    /// </summary>
    /// <param name="caseName">Безопасное имя сценария.</param>
    /// <param name="output">Полученный DTO сканирования.</param>
    /// <param name="expectedCount">Ожидаемое число уникальных находок.</param>
    /// <exception cref="InvalidOperationException">Число находок не совпало с ожидаемым.</exception>
    private static void EnsureOutput(
        string caseName,
        ScannedTextDto output,
        int expectedCount)
    {
        // Ошибка подготовки не должна содержать текст или значения координат.
        if (output.Findings.Count != expectedCount)
        {
            throw new InvalidOperationException(
                $"Сценарий {caseName} подготовлен неверно: ожидалось находок {expectedCount}, получено {output.Findings.Count}.");
        }
    }

    /// <summary>
    /// Создаёт вход с 50 процентами точных повторов.
    /// </summary>
    /// <returns>Массив из 16 384 находок, содержащий 8 192 уникальные пары.</returns>
    private static Finding[] CreateDuplicates()
    {
        // Каждая уникальная находка повторяется сразу дважды, чтобы повторы были перемешаны с уникальными входами.
        const int uniqueCount = 8_192;
        var findings = new Finding[uniqueCount * 2];

        for (int i = 0; i < uniqueCount; i++)
        {
            Finding unique = PrimitiveInputs.DenseFindings[i];
            findings[i * 2] = unique;
            findings[i * 2 + 1] = unique;
        }

        return findings;
    }

    /// <summary>
    /// Создаёт вход с одинаковым началом, разными длинами и всеми категориями.
    /// </summary>
    /// <returns>Массив из 16 384 различных находок.</returns>
    private static Finding[] CreateSameStartFindings()
    {
        // Четыре находки на общее начало проверяют сортировку по длине и категории, а также сохранение разных категорий.
        const int count = 16_384;
        var findings = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            int group = i / 4;
            int variant = i % 4;
            long start = 16L + group * 20L;
            long length = variant == 3 ? 6L : 4L;
            EntityCategory category = variant switch
            {
                0 => EntityCategory.Phone,
                1 => EntityCategory.Email,
                2 => EntityCategory.Inn,
                _ => EntityCategory.Phone
            };
            findings[i] = PrimitiveInputs.CreateFinding(
                start,
                length,
                category);
        }

        return findings;
    }

    /// <summary>
    /// Создаёт серию пересекающихся находок разных категорий.
    /// </summary>
    /// <returns>Массив из 16 384 пересекающихся находок.</returns>
    private static Finding[] CreateOverlappingFindings()
    {
        // Шаг шесть при длине двенадцать даёт систематические пересечения соседних гипотез.
        const int count = 16_384;
        var findings = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            EntityCategory category = (i % 3) switch
            {
                0 => EntityCategory.Phone,
                1 => EntityCategory.Email,
                _ => EntityCategory.Inn
            };
            findings[i] = PrimitiveInputs.CreateFinding(
                16L + i * 6L,
                12L,
                category);
        }

        return findings;
    }

    /// <summary>
    /// Создаёт последовательность находок в обратном порядке.
    /// </summary>
    /// <returns>Массив из 16 384 находок по убыванию начала.</returns>
    private static Finding[] CreateReversedFindings()
    {
        // Сначала строится обычная серия, затем элементы переставляются в обратном порядке.
        const int count = 16_384;
        var findings = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            int sourceIndex = count - 1 - i;
            findings[i] = PrimitiveInputs.DenseFindings[sourceIndex];
        }

        return findings;
    }

    /// <summary>
    /// Хранит подготовленные обработчики двух режимов и общий запрос одного сценария.
    /// </summary>
    internal sealed class PreparedScan
    {
        /// <summary>
        /// Инициализирует подготовленные значения и зависимости сценария.
        /// </summary>
        /// <param name="readyHandler">Обработчик с готовыми находками.</param>
        /// <param name="creatingHandler">Обработчик с созданием находок.</param>
        /// <param name="query">Запрос с синтетическим текстом.</param>
        /// <param name="expected">Независимый эталон упорядоченных DTO.</param>
        /// <param name="detectorCount">Число детекторов, переданных обработчику.</param>
        public PreparedScan(
            ScanTextQueryHandler readyHandler,
            ScanTextQueryHandler creatingHandler,
            ScanTextQuery query,
            FindingDto[] expected,
            int detectorCount)
        {
            ArgumentNullException.ThrowIfNull(readyHandler);
            ArgumentNullException.ThrowIfNull(creatingHandler);
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(expected);

            ReadyHandler = readyHandler;
            CreatingHandler = creatingHandler;
            Query = query;
            Expected = expected;
            DetectorCount = detectorCount;
        }

        /// <summary>
        /// Возвращает обработчик режима готовых находок.
        /// </summary>
        public ScanTextQueryHandler ReadyHandler { get; }

        /// <summary>
        /// Возвращает обработчик режима создания находок.
        /// </summary>
        public ScanTextQueryHandler CreatingHandler { get; }

        /// <summary>
        /// Возвращает подготовленный запрос сканирования.
        /// </summary>
        public ScanTextQuery Query { get; }

        /// <summary>
        /// Возвращает независимый эталон упорядоченных DTO.
        /// </summary>
        public FindingDto[] Expected { get; }

        /// <summary>
        /// Возвращает число детекторов, переданных обработчику.
        /// </summary>
        public int DetectorCount { get; }
    }
}

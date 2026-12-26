using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Common;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Benchmarks.Primitives;

/// <summary>
/// Измеряет реальный <see cref="ScanTextQueryHandler"/> в режимах готовых и заново создаваемых находок.
/// </summary>
/// <remarks>
/// Синтетический детектор не ищет персональные данные: он возвращает подготовленные находки либо вызывает<br/>
/// доменные фабрики для подготовленных координат внутри DetectAsync. Оба режима дают одинаковый список DTO,<br/>
/// что проверяется вне измерения. Измеряемый вызов включает валидацию запроса, работу обработчика и создание DTO.
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 12, launchCount: 1)]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class ScanTextBenchmarks
{
    private readonly Dictionary<int, PreparedScan> _dense = new Dictionary<int, PreparedScan>();
    private readonly Dictionary<int, PreparedScan> _threeDetectors = new Dictionary<int, PreparedScan>();
    private PreparedScan _empty = null!;
    private PreparedScan _single = null!;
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

        // Пустой список и одна находка показывают фиксированную стоимость сценария.
        _empty = PreparePair("empty", Array.Empty<Finding>(), expectedCount: 0);
        _single = PreparePair(
            "single",
            new[] { PrimitiveInputs.CreateFinding(16L, 4L, EntityCategory.Phone) },
            expectedCount: 1);

        // Плотная серия расширяется до ста тысяч находок на допустимом тексте.
        int[] denseCounts = [1_000, 16_384, PrimitiveInputs.DenseFindingCount];
        for (int i = 0; i < denseCounts.Length; i++)
        {
            int count = denseCounts[i];
            var segment = new ArraySegment<Finding>(PrimitiveInputs.DenseFindings, 0, count);
            _dense.Add(count, PreparePair($"dense-{count}", segment, expectedCount: count));
        }

        // Половина повторов перемешана с уникальными находками; в выдаче остаётся половина.
        _duplicates = PreparePair("duplicates-50", CreateDuplicates(), expectedCount: 8_192);

        // Одинаковое начало с разными длинами и категориями проверяет сортировку и отсутствие ложной дедупликации.
        _sameStart = PreparePair("same-start-categories", CreateSameStartFindings(), expectedCount: 16_384);

        // Пересекающиеся диапазоны сохраняются и не сливаются.
        _overlaps = PreparePair("overlaps", CreateOverlappingFindings(), expectedCount: 16_384);

        // Обратный порядок входа должен дать тот же упорядоченный результат.
        _reverse = PreparePair("reverse", CreateReversedFindings(), expectedCount: 16_384);

        // Несколько последовательных детекторов проверяются на тысяче и шестнадцати тысячах находок каждого.
        int[] multiCounts = [1_000, 16_384];
        for (int i = 0; i < multiCounts.Length; i++)
        {
            int count = multiCounts[i];
            _threeDetectors.Add(count, PrepareThreeDetectors(count));
        }
    }

    /// <summary>
    /// Сканирует текст с готовым пустым списком находок.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark(Baseline = true)]
    public long Scan_Ready_Empty()
    {
        // В готовом режиме пустой список и задача уже созданы вне измерения.
        return Run(_empty.ReadyHandler, _empty.Query);
    }

    /// <summary>
    /// Сканирует текст с созданием пустого списка находок в детекторе.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_Empty()
    {
        // В режиме создания детектор также проходит свою ветку вызова, но не создаёт находок.
        return Run(_empty.CreatingHandler, _empty.Query);
    }

    /// <summary>
    /// Сканирует текст с одной готовой находкой.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Ready_Single()
    {
        // Единственная находка проходит все стадии валидации, дедупликации и преобразования в DTO.
        return Run(_single.ReadyHandler, _single.Query);
    }

    /// <summary>
    /// Сканирует текст с созданием одной находки в детекторе.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_Single()
    {
        // К обработчику добавляется стоимость двух доменных фабрик внутри измеряемого вызова.
        return Run(_single.CreatingHandler, _single.Query);
    }

    /// <summary>
    /// Сканирует плотный набор готовых находок одного детектора.
    /// </summary>
    /// <param name="count">Число находок: 1 000, 16 384 или 100 000.</param>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(100_000)]
    public long Scan_Ready_Dense(int count)
    {
        // Подготовленный список не создаёт находки внутри измерения.
        return Run(_dense[count].ReadyHandler, _dense[count].Query);
    }

    /// <summary>
    /// Сканирует плотный набор находок, создаваемых в детекторе при каждом вызове.
    /// </summary>
    /// <param name="count">Число находок: 1 000, 16 384 или 100 000.</param>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(100_000)]
    public long Scan_Creating_Dense(int count)
    {
        // Детектор заново создаёт каждую пару TextRange и Finding, а обработчик обрабатывает готовый список.
        return Run(_dense[count].CreatingHandler, _dense[count].Query);
    }

    /// <summary>
    /// Сканирует набор, в котором половина входных находок является точными повторами.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Ready_Duplicates50()
    {
        // Во входе 16 384 находки, из которых 8 192 являются повторами.
        return Run(_duplicates.ReadyHandler, _duplicates.Query);
    }

    /// <summary>
    /// Сканирует набор с повторами, создаваемыми детектором заново.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_Duplicates50()
    {
        // Создаются все 16 384 входа, после чего обработчик оставляет 8 192 уникальных.
        return Run(_duplicates.CreatingHandler, _duplicates.Query);
    }

    /// <summary>
    /// Сканирует готовые находки с одинаковым началом, разными длинами и категориями.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Ready_SameStartAndCategories()
    {
        // Дедупликация не должна удалять разные категории или длины на общем диапазоне.
        return Run(_sameStart.ReadyHandler, _sameStart.Query);
    }

    /// <summary>
    /// Сканирует создаваемые находки с одинаковым началом и разными категориями.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_SameStartAndCategories()
    {
        // Все 16 384 различные тройки создаются заново и остаются в выдаче.
        return Run(_sameStart.CreatingHandler, _sameStart.Query);
    }

    /// <summary>
    /// Сканирует готовые пересекающиеся находки.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Ready_Overlaps()
    {
        // Пересечения сохраняются как отдельные гипотезы и сортируются без слияния.
        return Run(_overlaps.ReadyHandler, _overlaps.Query);
    }

    /// <summary>
    /// Сканирует пересекающиеся находки, создаваемые детектором заново.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_Overlaps()
    {
        // Создание 16 384 пересекающихся входов входит в измеряемую стоимость.
        return Run(_overlaps.CreatingHandler, _overlaps.Query);
    }

    /// <summary>
    /// Сканирует готовые находки в обратном порядке.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Ready_ReverseOrder()
    {
        // Обратный вход проверяет детерминированную сортировку по началу, длине и категории.
        return Run(_reverse.ReadyHandler, _reverse.Query);
    }

    /// <summary>
    /// Сканирует создаваемые находки в обратном порядке.
    /// </summary>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    public long Scan_Creating_ReverseOrder()
    {
        // Создание находок в обратном порядке не должно менять итоговый список DTO.
        return Run(_reverse.CreatingHandler, _reverse.Query);
    }

    /// <summary>
    /// Сканирует готовые находки трёх последовательных детекторов.
    /// </summary>
    /// <param name="count">Число находок каждого детектора: 1 000 или 16 384.</param>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    public long Scan_Ready_ThreeDetectors(int count)
    {
        // Все три готовых списка созданы вне измерения, а обработчик обходит их последовательно.
        return Run(_threeDetectors[count].ReadyHandler, _threeDetectors[count].Query);
    }

    /// <summary>
    /// Сканирует находки, создаваемые тремя последовательными детекторами.
    /// </summary>
    /// <param name="count">Число находок каждого детектора: 1 000 или 16 384.</param>
    /// <returns>Контрольная сумма выданных DTO.</returns>
    [Benchmark]
    [Arguments(1_000)]
    [Arguments(16_384)]
    public long Scan_Creating_ThreeDetectors(int count)
    {
        // Каждый из трёх вызовов DetectAsync заново создаёт свой список находок.
        return Run(_threeDetectors[count].CreatingHandler, _threeDetectors[count].Query);
    }

    /// <summary>
    /// Выполняет реальный сценарий и возвращает контрольную сумму всех полей выданных DTO.
    /// </summary>
    /// <param name="handler">Подготовленный обработчик сканирования.</param>
    /// <param name="query">Подготовленный запрос с синтетическим текстом.</param>
    /// <returns>Контрольная сумма координат, категорий и числа находок.</returns>
    /// <exception cref="InvalidOperationException">Обработчик вернул отказ валидации на синтетических данных.</exception>
    private static long Run(ScanTextQueryHandler handler, ScanTextQuery query)
    {
        // Реальный HandleAsync завершается до использования результата, без собственного async-состояния бенчмарка.
        ScannedTextDto dto = Execute(handler, query);
        long checksum = 0;
        IReadOnlyList<FindingDto> findings = dto.Findings;
        for (int i = 0; i < findings.Count; i++)
        {
            // Суммируются все поля DTO, чтобы вычисление нельзя было удалить как неиспользуемое.
            FindingDto finding = findings[i];
            checksum += finding.Start + finding.Length + (int)finding.Category;
        }

        return checksum + findings.Count;
    }

    /// <summary>
    /// Вызывает обработчик и разбирает union результата без доступа к внутреннему представлению.
    /// </summary>
    /// <param name="handler">Подготовленный обработчик сканирования.</param>
    /// <param name="query">Подготовленный запрос.</param>
    /// <returns>Успешный DTO сканирования.</returns>
    /// <exception cref="InvalidOperationException">Получен неожиданный отказ валидации.</exception>
    private static ScannedTextDto Execute(ScanTextQueryHandler handler, ScanTextQuery query)
    {
        // Ожидание завершения обязательно: иначе измерялась бы только постановка задачи.
        ScanTextResult result = handler.HandleAsync(query, CancellationToken.None).GetAwaiter().GetResult();
        return result switch
        {
            ScannedTextDto dto => dto,
            ValidationFailed failed => throw new InvalidOperationException(
                $"Неожиданный отказ валидации сканирования на синтетических данных: {failed.Errors.Count}.")
        };
    }

    /// <summary>
    /// Готовит пару режимов одного детектора и проверяет совпадение их полной выдачи.
    /// </summary>
    /// <param name="caseName">Безопасное имя сценария для диагностики.</param>
    /// <param name="readyFindings">Подготовленные находки в порядке входного списка.</param>
    /// <param name="expectedCount">Ожидаемое число уникальных находок после обработки.</param>
    /// <returns>Пара обработчиков и общий запрос.</returns>
    private static PreparedScan PreparePair(
        string caseName,
        IReadOnlyList<Finding> readyFindings,
        int expectedCount)
    {
        // Числовые координаты извлекаются из тех же находок вне измерения для режима создания.
        ExtractCoordinates(readyFindings, out long[] starts, out long[] lengths, out EntityCategory[] categories);
        var readyDetector = SyntheticEntityDetector.FromReadyFindings(readyFindings);
        var creatingDetector = SyntheticEntityDetector.FromCoordinates(
            starts,
            lengths,
            categories,
            readyFindings.Count);
        var readyHandler = new ScanTextQueryHandler(new ScanTextQueryValidator(), new IEntityDetector[] { readyDetector });
        var creatingHandler = new ScanTextQueryHandler(new ScanTextQueryValidator(), new IEntityDetector[] { creatingDetector });
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);

        // Полная выдача двух режимов сравнивается до измерения, включая порядок и каждую тройку полей.
        ScannedTextDto readyOutput = Execute(readyHandler, query);
        ScannedTextDto creatingOutput = Execute(creatingHandler, query);
        EnsureOutput(caseName, readyOutput, expectedCount);
        EnsureOutput($"{caseName}-creating", creatingOutput, expectedCount);
        EnsureSameOutput(caseName, readyOutput, creatingOutput);
        return new PreparedScan(readyHandler, creatingHandler, query);
    }

    /// <summary>
    /// Готовит тройку последовательных детекторов и проверяет совпадение выдачи двух режимов.
    /// </summary>
    /// <param name="count">Число находок каждого детектора.</param>
    /// <returns>Пара обработчиков с тремя детекторами и общий запрос.</returns>
    private static PreparedScan PrepareThreeDetectors(int count)
    {
        // Каждый детектор получает собственные координаты, чтобы результаты не совпадали как дубликаты.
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
                findings[i] = PrimitiveInputs.CreateFinding(firstStart + i * 10L, 4L, category);
            }

            // Для режима создания извлекаются заранее вычисленные координаты этого же списка.
            ExtractCoordinates(findings, out long[] starts, out long[] lengths, out EntityCategory[] categories);
            readyDetectors[detectorIndex] = SyntheticEntityDetector.FromReadyFindings(findings);
            creatingDetectors[detectorIndex] = SyntheticEntityDetector.FromCoordinates(starts, lengths, categories, count);
        }

        // Обработчик получает три детектора в фиксированном порядке.
        var readyHandler = new ScanTextQueryHandler(new ScanTextQueryValidator(), readyDetectors);
        var creatingHandler = new ScanTextQueryHandler(new ScanTextQueryValidator(), creatingDetectors);
        var query = new ScanTextQuery(PrimitiveInputs.ScanText);
        ScannedTextDto readyOutput = Execute(readyHandler, query);
        ScannedTextDto creatingOutput = Execute(creatingHandler, query);
        string caseName = $"three-detectors-{count}";
        int expectedCount = count * 3;
        EnsureOutput(caseName, readyOutput, expectedCount);
        EnsureOutput($"{caseName}-creating", creatingOutput, expectedCount);
        EnsureSameOutput(caseName, readyOutput, creatingOutput);
        return new PreparedScan(readyHandler, creatingHandler, query);
    }

    /// <summary>
    /// Извлекает из находок числовые массивы для повторного создания тех же значений детектором.
    /// </summary>
    /// <param name="findings">Подготовленные доменные находки.</param>
    /// <param name="starts">Полученные начала диапазонов.</param>
    /// <param name="lengths">Полученные длины диапазонов.</param>
    /// <param name="categories">Полученные категории.</param>
    private static void ExtractCoordinates(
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
    private static void EnsureOutput(string caseName, ScannedTextDto output, int expectedCount)
    {
        // Ошибка подготовки не должна содержать текст или значения координат.
        if (output.Findings.Count != expectedCount)
        {
            throw new InvalidOperationException(
                $"Сценарий {caseName} подготовлен неверно: ожидалось находок {expectedCount}, получено {output.Findings.Count}.");
        }
    }

    /// <summary>
    /// Проверяет полное совпадение списков DTO двух режимов вне измерения.
    /// </summary>
    /// <param name="caseName">Безопасное имя сценария.</param>
    /// <param name="expected">Выдача режима готовых находок.</param>
    /// <param name="actual">Выдача режима создания находок.</param>
    /// <exception cref="InvalidOperationException">Обнаружено отличие хотя бы в одном элементе или порядке.</exception>
    private static void EnsureSameOutput(string caseName, ScannedTextDto expected, ScannedTextDto actual)
    {
        // Сравниваются длина списка и каждая тройка Start, Length, Category в порядке выдачи.
        if (expected.Findings.Count != actual.Findings.Count)
        {
            throw new InvalidOperationException(
                $"Режимы сценария {caseName} вернули разное число находок: {expected.Findings.Count} и {actual.Findings.Count}.");
        }

        for (int i = 0; i < expected.Findings.Count; i++)
        {
            FindingDto left = expected.Findings[i];
            FindingDto right = actual.Findings[i];
            if (left.Start != right.Start)
            {
                throw new InvalidOperationException(
                    $"Режимы сценария {caseName} разошлись в элементе {i}: поле Start.");
            }

            if (left.Length != right.Length)
            {
                throw new InvalidOperationException(
                    $"Режимы сценария {caseName} разошлись в элементе {i}: поле Length.");
            }

            if (left.Category != right.Category)
            {
                throw new InvalidOperationException(
                    $"Режимы сценария {caseName} разошлись в элементе {i}: поле Category.");
            }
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
            findings[i] = PrimitiveInputs.CreateFinding(start, length, category);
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
            findings[i] = PrimitiveInputs.CreateFinding(16L + i * 6L, 12L, category);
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
    /// <param name="readyHandler">Обработчик с готовыми находками.</param>
    /// <param name="creatingHandler">Обработчик с созданием находок.</param>
    /// <param name="query">Запрос с синтетическим текстом.</param>
    private sealed class PreparedScan(
        ScanTextQueryHandler readyHandler,
        ScanTextQueryHandler creatingHandler,
        ScanTextQuery query)
    {
        /// <summary>
        /// Возвращает обработчик режима готовых находок.
        /// </summary>
        public ScanTextQueryHandler ReadyHandler { get; } = readyHandler;

        /// <summary>
        /// Возвращает обработчик режима создания находок.
        /// </summary>
        public ScanTextQueryHandler CreatingHandler { get; } = creatingHandler;

        /// <summary>
        /// Возвращает подготовленный запрос сканирования.
        /// </summary>
        public ScanTextQuery Query { get; } = query;
    }
}

using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Измеряет цепочки создания, проверки и потребления координат, запись в буфер и распределения отказов.
/// </summary>
/// <remarks>
/// Готовые массивы создаются в подготовке. Сравниваются потребитель, использующий все поля успешного значения,<br/>
/// путь только с признаком отказа, публичная и внутренняя проверка, а также сгруппированные и перемешанные отказы.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class PrimitiveSequenceBenchmarks
{
    private const int _failureSeriesCount = 16_384;
    private const int _bufferCapacity = 262_144;

    private SourceText _source = null!;
    private Finding[] _readyFindings = null!;
    private long[] _starts = null!;
    private long[] _lengths = null!;
    private EntityCategory[] _categories = null!;
    private TextRange[] _buffer = null!;
    private TextRange[] _mixed0 = null!;
    private TextRange[] _mixed1 = null!;
    private TextRange[] _mixed50 = null!;
    private TextRange[] _mixed100 = null!;
    private TextRange[] _grouped1 = null!;
    private TextRange[] _grouped50 = null!;

    /// <summary>
    /// Готовит окно, находки, массивы координат и нагрузки с отказами вне измерения.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Все варианты проходят проверку эквивалентности до первого замера.
        PrimitiveEquivalence.EnsureEquivalent();

        // Окно совпадает с допустимым текстом ScanText, а диапазоны находок лежат в его ASCII-части.
        _source = SourceText.Create(PrimitiveInputs.ScanText) switch
        {
            SourceText value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };
        _readyFindings = PrimitiveInputs.DenseFindings;
        _starts = PrimitiveInputs.DenseStarts;
        _lengths = PrimitiveInputs.DenseLengths;
        _categories = PrimitiveInputs.DenseCategories;

        // Буфер выделяется один раз и перезаписывается в каждом измеряемом вызове.
        _buffer = new TextRange[_bufferCapacity];

        // Нагрузки с отказами имеют одинаковое число элементов и различаются только их расположением.
        _mixed0 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            0,
            grouped: false);
        _mixed1 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            1,
            grouped: false);
        _mixed50 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            50,
            grouped: false);
        _mixed100 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            100,
            grouped: false);
        _grouped1 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            1,
            grouped: true);
        _grouped50 = PrimitiveInputs.CreateFailureRanges(
            _failureSeriesCount,
            50,
            grouped: true);
    }

    /// <summary>
    /// Проверяет готовые находки публичным ValidateRange и использует все поля успешного значения.
    /// </summary>
    /// <param name="count">Число обрабатываемых находок.</param>
    /// <returns>Контрольная сумма координат, категории и подтверждённого диапазона.</returns>
    [Benchmark(Baseline = true)]
    [Arguments(1)]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    [Arguments(1_048_576)]
    public long Chain_Ready_PublicValidation(int count)
    {
        // Публичная проверка создаёт упаковку успешного TextRange на каждой находке.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            Finding finding = _readyFindings[i];
            checksum += _source.ValidateRange(finding.Range) switch
            {
                TextRange validated => finding.Range.Start + finding.Range.Length + (int)finding.Category + validated.End,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
            };
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет готовые находки внутренним правилом и использует все поля успешного значения.
    /// </summary>
    /// <param name="count">Число обрабатываемых находок.</param>
    /// <returns>Контрольная сумма координат, категории и подтверждённого диапазона.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    [Arguments(1_048_576)]
    public long Chain_Ready_InternalValidation(int count)
    {
        // Внутренний потребитель проверяет только ошибку и не упаковывает подтверждённый диапазон.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            Finding finding = _readyFindings[i];
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                finding.Range);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCore на синтетических данных: {error.Code}.");
            }

            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category + finding.Range.End;
        }

        return checksum + count;
    }

    /// <summary>
    /// Создаёт диапазон и находку, затем проверяет её публичным ValidateRange.
    /// </summary>
    /// <param name="count">Число создаваемых и проверяемых находок.</param>
    /// <returns>Контрольная сумма всех использованных полей.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    [Arguments(1_048_576)]
    public long Chain_Create_PublicValidation(int count)
    {
        // Полная продуктовая цепочка платит упаковкой TextRange, Finding и результата проверки.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = TextRange.Create(
                _starts[i],
                _lengths[i]) switch
            {
                TextRange value => value,
                OperationError rangeError => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {rangeError.Code}.")
            };
            Finding finding = Finding.Create(
                range,
                _categories[i]) switch
            {
                Finding value => value,
                OperationError findingError => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {findingError.Code}.")
            };
            checksum += _source.ValidateRange(finding.Range) switch
            {
                TextRange validated => finding.Range.Start + finding.Range.Length + (int)finding.Category + validated.End,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
            };
        }

        return checksum + count;
    }

    /// <summary>
    /// Создаёт диапазон и находку публичными фабриками, затем проверяет её внутренним правилом.
    /// </summary>
    /// <param name="count">Число создаваемых и проверяемых находок.</param>
    /// <returns>Контрольная сумма всех использованных полей.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    [Arguments(1_048_576)]
    public long Chain_Create_InternalValidation(int count)
    {
        // Фабрики сохраняют публичный контракт, но проверка уже не добавляет третью упаковку.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = TextRange.Create(
                _starts[i],
                _lengths[i]) switch
            {
                TextRange value => value,
                OperationError rangeError => throw new InvalidOperationException(
                    $"Невозможный отказ TextRange.Create на синтетических данных: {rangeError.Code}.")
            };
            Finding finding = Finding.Create(
                range,
                _categories[i]) switch
            {
                Finding value => value,
                OperationError findingError => throw new InvalidOperationException(
                    $"Невозможный отказ Finding.Create на синтетических данных: {findingError.Code}.")
            };
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                finding.Range);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCore на синтетических данных: {error.Code}.");
            }

            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category + finding.Range.End;
        }

        return checksum + count;
    }

    /// <summary>
    /// Выполняет всю цепочку на модельных структурах без ссылочной упаковки успешных значений.
    /// </summary>
    /// <param name="count">Число создаваемых и проверяемых моделей.</param>
    /// <returns>Контрольная сумма всех использованных полей.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(1_000)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    [Arguments(1_048_576)]
    public long Chain_Create_ModelTryAll(int count)
    {
        // Все три операции работают со структурами и out-параметрами, поэтому успех не выделяет память.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            if (!PrimitiveCandidates.TryCreateRange(
                _starts[i],
                _lengths[i],
                out RangeCandidate range,
                out OperationError? rangeError))
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ TryCreateRange на синтетических данных: {rangeError?.Code}.");
            }

            if (!PrimitiveCandidates.TryCreateFinding(
                range,
                _categories[i],
                out FindingCandidate finding,
                out OperationError? findingError))
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ TryCreateFinding на синтетических данных: {findingError?.Code}.");
            }

            OperationError? validationError = PrimitiveCandidates.ValidateRangeCandidateCore(
                _source,
                finding.Range);

            if (validationError is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCandidateCore на синтетических данных: {validationError.Code}.");
            }

            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category + finding.Range.End;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет готовые находки публичным методом и записывает результаты в заранее подготовленный буфер.
    /// </summary>
    /// <param name="count">Число обрабатываемых находок.</param>
    /// <returns>Контрольная сумма полей находок и записанных диапазонов.</returns>
    [Benchmark]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Chain_Ready_Buffer_PublicValidation(int count)
    {
        // Буфер устраняет аллокацию коллекции, но не упаковку успешного результата публичной проверки.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            Finding finding = _readyFindings[i];
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
            _buffer[i] = _source.ValidateRange(finding.Range) switch
            {
                TextRange validated => validated,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
            };
        }

        for (int i = 0; i < count; i++)
        {
            // Второй проход читает буфер, чтобы запись не могла быть удалена как неиспользуемая.
            TextRange range = _buffer[i];
            checksum += range.Start + range.Length + range.End;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет готовые находки внутренним правилом и записывает подтверждённые диапазоны в буфер.
    /// </summary>
    /// <param name="count">Число обрабатываемых находок.</param>
    /// <returns>Контрольная сумма полей находок и записанных диапазонов.</returns>
    [Benchmark]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Chain_Ready_Buffer_InternalValidation(int count)
    {
        // Внутренний путь не упаковывает значение, а буфер только сохраняет уже готовые координаты.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            Finding finding = _readyFindings[i];
            checksum += finding.Range.Start + finding.Range.Length + (int)finding.Category;
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                finding.Range);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCore на синтетических данных: {error.Code}.");
            }

            _buffer[i] = finding.Range;
        }

        for (int i = 0; i < count; i++)
        {
            // Второй проход использует записанные значения и не даёт оптимизатору удалить запись.
            TextRange range = _buffer[i];
            checksum += range.Start + range.Length + range.End;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет готовые находки публичным методом, используя только признак отсутствия отказа.
    /// </summary>
    /// <returns>Число успешно проверенных находок.</returns>
    [Benchmark]
    public long Guard_PublicValidation()
    {
        // Даже если значение не нужно потребителю, публичный контракт уже упаковал его внутри ValidateRange.
        long accepted = 0;

        for (int i = 0; i < _failureSeriesCount; i++)
        {
            accepted += _source.ValidateRange(_readyFindings[i].Range) switch
            {
                TextRange => 1L,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
            };
        }

        return accepted;
    }

    /// <summary>
    /// Проверяет готовые находки внутренним правилом, используя только признак отсутствия отказа.
    /// </summary>
    /// <returns>Число успешно проверенных находок.</returns>
    [Benchmark]
    public long Guard_InternalValidation()
    {
        // Внутреннему потребителю признака достаточно проверить null без материализации значения и ошибки.
        long accepted = 0;

        for (int i = 0; i < _failureSeriesCount; i++)
        {
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                _readyFindings[i].Range);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCore на синтетических данных: {error.Code}.");
            }

            accepted++;
        }

        return accepted;
    }

    /// <summary>
    /// Проверяет перемешанную серию с заданной долей отказов публичным методом.
    /// </summary>
    /// <param name="failurePercent">Доля отказов от 0 до 100.</param>
    /// <returns>Контрольная сумма значений и причин отказов.</returns>
    [Benchmark]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(50)]
    [Arguments(100)]
    public long Validation_Public_Mixed(int failurePercent)
    {
        // Публичный путь создаёт упаковку или ошибку на каждом элементе независимо от доли отказов.
        TextRange[] ranges = GetMixedRanges(failurePercent);
        long checksum = 0;

        for (int i = 0; i < ranges.Length; i++)
        {
            checksum += _source.ValidateRange(ranges[i]) switch
            {
                TextRange range => range.Start + range.Length,
                OperationError error => error.Code.Length + error.Message.Length
            };
        }

        return checksum + ranges.Length;
    }

    /// <summary>
    /// Проверяет перемешанную серию с заданной долей отказов внутренним правилом.
    /// </summary>
    /// <param name="failurePercent">Доля отказов от 0 до 100.</param>
    /// <returns>Контрольная сумма значений и причин отказов.</returns>
    [Benchmark]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(50)]
    [Arguments(100)]
    public long Validation_Internal_Mixed(int failurePercent)
    {
        // Внутренний путь выделяет ошибку только на отказе, а успех обрабатывает без аллокаций.
        TextRange[] ranges = GetMixedRanges(failurePercent);
        long checksum = 0;

        for (int i = 0; i < ranges.Length; i++)
        {
            TextRange range = ranges[i];
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                range);
            checksum += error is null ? range.Start + range.Length : error.Code.Length + error.Message.Length;
        }

        return checksum + ranges.Length;
    }

    /// <summary>
    /// Проверяет сгруппированную серию с заданной долей отказов публичным методом.
    /// </summary>
    /// <param name="failurePercent">Доля отказов 1 или 50 процентов.</param>
    /// <returns>Контрольная сумма значений и причин отказов.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(50)]
    public long Validation_Public_Grouped(int failurePercent)
    {
        // Сгруппированные отказы проверяют влияние локальности ветвей на публичный путь.
        TextRange[] ranges = GetGroupedRanges(failurePercent);
        long checksum = 0;

        for (int i = 0; i < ranges.Length; i++)
        {
            checksum += _source.ValidateRange(ranges[i]) switch
            {
                TextRange range => range.Start + range.Length,
                OperationError error => error.Code.Length + error.Message.Length
            };
        }

        return checksum + ranges.Length;
    }

    /// <summary>
    /// Проверяет сгруппированную серию с заданной долей отказов внутренним правилом.
    /// </summary>
    /// <param name="failurePercent">Доля отказов 1 или 50 процентов.</param>
    /// <returns>Контрольная сумма значений и причин отказов.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(50)]
    public long Validation_Internal_Grouped(int failurePercent)
    {
        // Внутренний путь на сгруппированных отказах выделяет ошибки только в начале серии.
        TextRange[] ranges = GetGroupedRanges(failurePercent);
        long checksum = 0;

        for (int i = 0; i < ranges.Length; i++)
        {
            TextRange range = ranges[i];
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                range);
            checksum += error is null ? range.Start + range.Length : error.Code.Length + error.Message.Length;
        }

        return checksum + ranges.Length;
    }

    /// <summary>
    /// Возвращает подготовленную перемешанную серию для указанной доли отказов.
    /// </summary>
    /// <param name="failurePercent">Доля отказов 0, 1, 50 или 100 процентов.</param>
    /// <returns>Массив диапазонов, подготовленный вне измерения.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Доля отказов не входит в подготовленный набор.</exception>
    private TextRange[] GetMixedRanges(int failurePercent)
    {
        // Выбор ссылки на заранее подготовленный массив не создаёт коллекцию во время измерения.
        return failurePercent switch
        {
            0 => _mixed0,
            1 => _mixed1,
            50 => _mixed50,
            100 => _mixed100,
            _ => throw new ArgumentOutOfRangeException(
                nameof(failurePercent),
                failurePercent,
                "Нет подготовленной перемешанной серии.")
        };
    }

    /// <summary>
    /// Возвращает подготовленную сгруппированную серию для указанной доли отказов.
    /// </summary>
    /// <param name="failurePercent">Доля отказов 1 или 50 процентов.</param>
    /// <returns>Массив диапазонов, подготовленный вне измерения.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Доля отказов не входит в подготовленный набор.</exception>
    private TextRange[] GetGroupedRanges(int failurePercent)
    {
        // Ссылки на массивы уже существуют, поэтому метод не добавляет измеряемых аллокаций.
        return failurePercent switch
        {
            1 => _grouped1,
            50 => _grouped50,
            _ => throw new ArgumentOutOfRangeException(
                nameof(failurePercent),
                failurePercent,
                "Нет подготовленной сгруппированной серии.")
        };
    }
}

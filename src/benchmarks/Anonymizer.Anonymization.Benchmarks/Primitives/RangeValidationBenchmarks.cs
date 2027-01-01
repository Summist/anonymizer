using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Сравнивает публичную проверку диапазона с Try-методами, специализированной структурой и внутренним путём.
/// </summary>
/// <remarks>
/// Во всех случаях проверяются одни и те же заранее созданные диапазоны. Успешный путь показывает цену упаковки<br/>
/// структуры в общий union, а отдельные методы отказов сравнивают материализацию ошибки без изменения правил.
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 12, launchCount: 1)]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class RangeValidationBenchmarks
{
    private const int _maxValidationCount = 262_144;

    private SourceText _source = null!;
    private TextRange[] _validRanges = null!;
    private TextRange _splitRange;
    private TextRange _outOfBoundsRange;

    /// <summary>
    /// Готовит окно и валидные диапазоны вне измерения и проверяет эквивалентность вариантов.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Эквивалентность вариантов подтверждается до измерения, чтобы некорректный способ не участвовал в выборе.
        PrimitiveEquivalence.EnsureEquivalent();

        // Окно совпадает с синтетическим текстом ScanText и содержит Unicode-префикс.
        _source = SourceText.Create(PrimitiveInputs.ScanText) switch
        {
            SourceText value => value,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ SourceText.Create на синтетических данных: {error.Code}.")
        };

        // Диапазоны берутся из заранее созданных находок и потому гарантированно не разрезают суррогаты.
        _validRanges = new TextRange[_maxValidationCount];

        for (int i = 0; i < _validRanges.Length; i++)
        {
            _validRanges[i] = PrimitiveInputs.DenseFindings[i].Range;
        }

        // Отдельные входы представляют разрез эмодзи и корректный диапазон за концом окна.
        _splitRange = PrimitiveInputs.CreateRange(
            0L,
            1L);
        _outOfBoundsRange = PrimitiveInputs.CreateRange(
            PrimitiveInputs.ScanTextLength,
            1L);
    }

    /// <summary>
    /// Проверяет серию диапазонов публичным методом с общим Result.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов; один означает одиночную операцию.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark(Baseline = true)]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_Result(int count)
    {
        // Публичный ValidateRange упаковывает успешный TextRange в общий union на каждой итерации.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            checksum += _source.ValidateRange(_validRanges[i]) switch
            {
                TextRange range => range.Start + range.Length,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ SourceText.ValidateRange на синтетических данных: {error.Code}.")
            };
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов контрольной моделью с общим Result.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_ControlResult(int count)
    {
        // Контрольная модель показывает ожидаемую цену того же представления результата.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            checksum += PrimitiveCandidates.ValidateRangeControlResult(
                _source,
                _validRanges[i]) switch
            {
                RangeCandidate range => range.Start + range.Length,
                OperationError error => throw new InvalidOperationException(
                    $"Невозможный отказ контрольной проверки на синтетических данных: {error.Code}.")
            };
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов Try-методом с полной ошибкой в out-параметре.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_TryFullError(int count)
    {
        // На успехе ошибка равна null, а структура диапазона не упаковывается.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = _validRanges[i];

            if (!PrimitiveCandidates.TryValidateRangeFull(
                _source,
                range,
                out OperationError? error))
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ TryValidateRangeFull на синтетических данных: {error?.Code}.");
            }

            checksum += range.Start + range.Length;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов Try-методом с передачей диапазона по ссылке in.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_TryIn(int count)
    {
        // Изолируется способ передачи структуры; алгоритм проверки совпадает с TryFullError.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = _validRanges[i];

            if (!PrimitiveCandidates.TryValidateRangeIn(
                _source,
                in range,
                out OperationError? error))
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ TryValidateRangeIn на синтетических данных: {error?.Code}.");
            }

            checksum += range.Start + range.Length;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов Try-методом только с промежуточным кодом отказа.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_TryCode(int count)
    {
        // Потребителю признака отказа не нужна материализованная ошибка на успешном пути.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = _validRanges[i];

            if (!PrimitiveCandidates.TryValidateRangeCode(
                _source,
                range,
                out byte failure))
            {
                OperationError error = PrimitiveCandidates.MaterializeValidationError(failure);

                throw new InvalidOperationException(
                    $"Невозможный отказ TryValidateRangeCode на синтетических данных: {error.Code}.");
            }

            checksum += range.Start + range.Length;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов специализированной неизменяемой структурой исхода.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_Outcome(int count)
    {
        // Копирование специализированной структуры может влиять на время сильнее, чем отсутствие упаковки.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            RangeOutcome outcome = PrimitiveCandidates.ValidateRangeOutcome(
                _source,
                _validRanges[i]);

            if (!outcome.TryGetValue(
                out RangeCandidate range,
                out OperationError? error))
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ RangeOutcome на синтетических данных: {error?.Code}.");
            }

            checksum += range.Start + range.Length;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов внутренним правилом, возвращающим ошибку или null.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма подтверждённых координат.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_InternalError(int count)
    {
        // Внутренний потребитель проверяет только отсутствие ошибки и не создаёт Result на успехе.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            TextRange range = _validRanges[i];
            OperationError? error = PrimitiveCandidates.ValidateRangeCore(
                _source,
                range);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCore на синтетических данных: {error.Code}.");
            }

            checksum += range.Start + range.Length;
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет серию диапазонов с однократным вычислением локальных границ через out-параметры.
    /// </summary>
    /// <param name="count">Число проверяемых диапазонов.</param>
    /// <returns>Контрольная сумма полученных локальных границ.</returns>
    [Benchmark]
    [Arguments(1)]
    [Arguments(16_384)]
    [Arguments(262_144)]
    public long Validate_WithLocalOut(int count)
    {
        // Потребитель получает готовые локальные границы для чтения без повторного вычитания смещения.
        long checksum = 0;

        for (int i = 0; i < count; i++)
        {
            OperationError? error = PrimitiveCandidates.ValidateRangeCoreWithLocals(
                _source,
                _validRanges[i],
                out int localStart,
                out int localEnd);

            if (error is not null)
            {
                throw new InvalidOperationException(
                    $"Невозможный отказ ValidateRangeCoreWithLocals на синтетических данных: {error.Code}.");
            }

            checksum += localStart + localEnd + (localEnd - localStart);
        }

        return checksum + count;
    }

    /// <summary>
    /// Проверяет публичным методом диапазон, разрезающий суррогатную пару.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Validate_SplitSurrogatePair_Result()
    {
        // Отказ проверки разреза пары создаёт безопасную ошибку и не возвращает TextRange.
        return _source.ValidateRange(_splitRange) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для разреза пары."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет внутренним правилом диапазон, разрезающий суррогатную пару.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Validate_SplitSurrogatePair_InternalError()
    {
        // На отказе внутренний путь создаёт ту же самую безопасную ошибку, что и публичный.
        OperationError? error = PrimitiveCandidates.ValidateRangeCore(
            _source,
            _splitRange);

        if (error is null)
        {
            throw new InvalidOperationException("Невозможный успех ValidateRangeCore для разреза пары.");
        }

        return error.Code.Length + error.Message.Length;
    }

    /// <summary>
    /// Проверяет публичным методом корректный диапазон за окном.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Validate_OutOfBounds_Result()
    {
        // Выход за окно имеет отдельный код range_out_of_bounds.
        return _source.ValidateRange(_outOfBoundsRange) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для диапазона вне окна."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет внутренним правилом корректный диапазон за окном.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Validate_OutOfBounds_InternalError()
    {
        // Внутренний путь сохраняет тот же код и сообщение выхода за окно.
        OperationError? error = PrimitiveCandidates.ValidateRangeCore(
            _source,
            _outOfBoundsRange);

        if (error is null)
        {
            throw new InvalidOperationException("Невозможный успех ValidateRangeCore для диапазона вне окна.");
        }

        return error.Code.Length + error.Message.Length;
    }

    /// <summary>
    /// Проверяет публичным методом диапазон по умолчанию.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Validate_Default_Result()
    {
        // Неинициализированный диапазон отклоняется до проверки границ окна.
        return _source.ValidateRange(default) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех ValidateRange для default."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Проверяет внутренним правилом диапазон по умолчанию.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Validate_Default_InternalError()
    {
        // Внутренний путь не подменяет default пустым успешным диапазоном.
        OperationError? error = PrimitiveCandidates.ValidateRangeCore(
            _source,
            default);

        if (error is null)
        {
            throw new InvalidOperationException("Невозможный успех ValidateRangeCore для default.");
        }

        return error.Code.Length + error.Message.Length;
    }
}

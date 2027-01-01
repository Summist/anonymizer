using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Сравнивает способы создания диапазона и стоимость успеха и каждого семантически разного отказа.
/// </summary>
/// <remarks>
/// Продуктовая фабрика и контрольная модель возвращают общий <see cref="Result{TValue, TError}"/>.<br/>
/// Try-варианты и специализированная структура работают только с модельными структурами стенда и не меняют публичный API.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class RangeFactoryBenchmarks
{
    private readonly long _validStart = 123_456L;
    private readonly long _validLength = 16L;
    private readonly long _negativeStart = -1L;
    private long _zeroLength;
    private readonly long _maxStart = long.MaxValue;
    private readonly long _unitLength = 1L;

    /// <summary>
    /// Готовит экземпляр стенда перед измерениями, сохраняя поле нулевой длины от постоянного свёртывания.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Нулевая длина вычисляется из полей экземпляра, чтобы оставаться входом отказа без константной подстановки.
        _zeroLength = _validLength - _validLength;
    }

    /// <summary>
    /// Создаёт валидный диапазон через публичную доменную фабрику с общим union.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданного диапазона.</returns>
    [Benchmark(Baseline = true)]
    public long Create_Valid_Result()
    {
        // Публичный контракт возвращает Result, поэтому успешная структура проходит через общий union.
        return TextRange.Create(
            _validStart,
            _validLength) switch
        {
            TextRange range => range.Start + range.Length + range.End,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ TextRange.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт валидный диапазон контрольной модели через такой же общий union.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_ControlResult()
    {
        // Контрольная модель нужна для проверки сопоставимости структуры и правил с реальным доменом.
        return RangeCandidate.Create(
            _validStart,
            _validLength) switch
        {
            RangeCandidate range => range.Start + range.Length + range.End,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ RangeCandidate.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт валидный диапазон Try-методом с полной ошибкой в out-параметре.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TryFullError()
    {
        // На успехе ошибка отсутствует, а модель возвращается без упаковки в union.
        if (!PrimitiveCandidates.TryCreateRange(
            _validStart,
            _validLength,
            out RangeCandidate range,
            out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateRange на синтетических данных: {error?.Code}.");
        }

        return range.Start + range.Length + range.End;
    }

    /// <summary>
    /// Создаёт валидный диапазон Try-методом с промежуточным кодом отказа.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TryCode()
    {
        // Успешный путь получает только код нарушения и не создаёт объект ошибки.
        if (!PrimitiveCandidates.TryCreateRangeCode(
            _validStart,
            _validLength,
            out RangeCandidate range,
            out byte failure))
        {
            OperationError error = PrimitiveCandidates.CreateRangeError(failure);

            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateRangeCode на синтетических данных: {error.Code}.");
        }

        return range.Start + range.Length + range.End;
    }

    /// <summary>
    /// Создаёт валидный диапазон с материализацией ошибки в отдельной холодной ветви.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TryColdFailure()
    {
        // Материализация отказа вынесена из горячего пути, но правила классификации остались общими.
        if (!PrimitiveCandidates.TryCreateRangeColdFailure(
            _validStart,
            _validLength,
            out RangeCandidate range,
            out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateRangeColdFailure на синтетических данных: {error?.Code}.");
        }

        return range.Start + range.Length + range.End;
    }

    /// <summary>
    /// Создаёт валидный диапазон в специализированной неизменяемой структуре исхода.
    /// </summary>
    /// <returns>Наблюдаемая сумма координат созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_Outcome()
    {
        // Структура явно различает успех и отказ, не упаковывая значение в ссылочный объект.
        RangeOutcome outcome = PrimitiveCandidates.CreateRangeOutcome(
            _validStart,
            _validLength);

        if (!outcome.TryGetValue(
            out RangeCandidate range,
            out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ RangeOutcome на синтетических данных: {error?.Code}.");
        }

        return range.Start + range.Length + range.End;
    }

    /// <summary>
    /// Создаёт диапазон с отрицательным началом через публичную фабрику.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_InvalidStart_Result()
    {
        // Отрицательное начало — отдельная ветвь отказа с собственным безопасным сообщением.
        return TextRange.Create(
            _negativeStart,
            _validLength) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех TextRange.Create с отрицательным началом."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт диапазон с нулевой длиной через публичную фабрику.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_ZeroLength_Result()
    {
        // Нулевая длина отклоняется отдельным правилом после проверки начала.
        return TextRange.Create(
            _validStart,
            _zeroLength) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех TextRange.Create с нулевой длиной."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт диапазон с переполнением конца через публичную фабрику.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_Overflow_Result()
    {
        // Переполнение на единицу проверяется до сложения и не приводит к исключению.
        return TextRange.Create(
            _maxStart,
            _unitLength) switch
        {
            TextRange => throw new InvalidOperationException("Невозможный успех TextRange.Create с переполнением конца."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт переполняющий диапазон контрольной моделью с общим union.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Create_Overflow_ControlResult()
    {
        // На отказе общий union хранит ссылку на ошибку и не упаковывает структуру значения.
        return RangeCandidate.Create(
            _maxStart,
            _unitLength) switch
        {
            RangeCandidate => throw new InvalidOperationException("Невозможный успех RangeCandidate.Create с переполнением конца."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт переполняющий диапазон Try-методом с полной ошибкой.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Create_Overflow_TryFullError()
    {
        // Полная ошибка материализуется на отказе так же, как в публичной фабрике.
        if (PrimitiveCandidates.TryCreateRange(
            _maxStart,
            _unitLength,
            out _,
            out OperationError? error) || error is null)
        {
            throw new InvalidOperationException("Невозможный успех TryCreateRange с переполнением конца.");
        }

        return error.Code.Length + error.Message.Length;
    }

    /// <summary>
    /// Создаёт переполняющий диапазон Try-методом только с промежуточным кодом.
    /// </summary>
    /// <returns>Наблюдаемый код нарушения правила.</returns>
    [Benchmark]
    public long Create_Overflow_TryCode()
    {
        // Потребителю, которому достаточно признака отказа, объект OperationError не нужен.
        if (PrimitiveCandidates.TryCreateRangeCode(
            _maxStart,
            _unitLength,
            out _,
            out byte failure))
        {
            throw new InvalidOperationException("Невозможный успех TryCreateRangeCode с переполнением конца.");
        }

        return failure;
    }

    /// <summary>
    /// Создаёт переполняющий диапазон Try-методом с холодной ветвью материализации ошибки.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Create_Overflow_TryColdFailure()
    {
        // На отказе холодный метод создаёт ту же ошибку, что и горячий Try-вариант.
        if (PrimitiveCandidates.TryCreateRangeColdFailure(
            _maxStart,
            _unitLength,
            out _,
            out OperationError? error) || error is null)
        {
            throw new InvalidOperationException("Невозможный успех TryCreateRangeColdFailure с переполнением конца.");
        }

        return error.Code.Length + error.Message.Length;
    }

    /// <summary>
    /// Создаёт переполняющий диапазон в специализированной структуре исхода.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Create_Overflow_Outcome()
    {
        // Отказ сохраняет ссылку на ошибку, а явный флаг не даёт спутать его с успехом.
        RangeOutcome outcome = PrimitiveCandidates.CreateRangeOutcome(
            _maxStart,
            _unitLength);

        if (outcome.TryGetValue(
            out _,
            out OperationError? error) || error is null)
        {
            throw new InvalidOperationException("Невозможный успех RangeOutcome с переполнением конца.");
        }

        return error.Code.Length + error.Message.Length;
    }
}

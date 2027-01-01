using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using BenchmarkDotNet.Attributes;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Сравнивает способы создания находки, проверки категории и передачи диапазона в вызов.
/// </summary>
/// <remarks>
/// Готовый диапазон создаётся вне измерения. Публичная фабрика и контрольная модель возвращают общий union,<br/>
/// а Try-варианты и специализированная структура исследуют устранение упаковки успешного значения.
/// </remarks>
[MemoryDiagnoser]
[ShortRunJob]
[SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "BenchmarkDotNet требует незапечатанный класс для генерации обёртки.")]
public class FindingFactoryBenchmarks
{
    private TextRange _range;
    private RangeCandidate _candidateRange;
    private EntityCategory _category;
    private readonly EntityCategory _defaultCategory = EntityCategory.Phone;
    private readonly EntityCategory _unknownCategory = (EntityCategory)999;

    /// <summary>
    /// Готовит диапазон и категорию вне измеряемого кода и проверяет эквивалентность вариантов.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // Эквивалентность проверяется до первого измерения, чтобы некорректный вариант не участвовал в выборе.
        PrimitiveEquivalence.EnsureEquivalent();

        // Диапазон создаётся один раз; его фабрика не входит в стоимость создания находки.
        _range = PrimitiveInputs.CreateRange(
            123_456L,
            16L);
        _candidateRange = RangeCandidate.FromValidated(_range);
        _category = EntityCategory.Inn;
    }

    /// <summary>
    /// Создаёт находку через публичную доменную фабрику с общим union.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной находки.</returns>
    [Benchmark(Baseline = true)]
    public long Create_Valid_Result()
    {
        // Успешная структура Finding проходит через общий Result и упаковывается в ссылочный объект.
        return Finding.Create(
            _range,
            _category) switch
        {
            Finding finding => finding.Range.Start + finding.Range.Length + (int)finding.Category,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ Finding.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт контрольную модель находки через такой же общий union.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_ControlResult()
    {
        // Контрольная модель повторяет форму и правила доменной находки для проверки сопоставимости.
        return FindingCandidate.Create(
            _candidateRange,
            _category) switch
        {
            FindingCandidate finding => finding.Range.Start + finding.Range.Length + (int)finding.Category,
            OperationError error => throw new InvalidOperationException(
                $"Невозможный отказ FindingCandidate.Create на синтетических данных: {error.Code}.")
        };
    }

    /// <summary>
    /// Создаёт модель находки Try-методом с полной ошибкой и проверкой категории через Enum.IsDefined.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TryFullError()
    {
        // На успехе возвращаются только структуры, а полная ошибка остаётся null.
        if (!PrimitiveCandidates.TryCreateFinding(
                _candidateRange,
                _category,
                out FindingCandidate finding,
                out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateFinding на синтетических данных: {error?.Code}.");
        }

        return finding.Range.Start + finding.Range.Length + (int)finding.Category;
    }

    /// <summary>
    /// Создаёт модель находки Try-методом с явной проверкой категории через switch.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TrySwitch()
    {
        // Изолированно проверяется замена Enum.IsDefined явным сопоставлением объявленных членов.
        if (!PrimitiveCandidates.TryCreateFindingSwitch(
                _candidateRange,
                _category,
                out FindingCandidate finding,
                out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateFindingSwitch на синтетических данных: {error?.Code}.");
        }

        return finding.Range.Start + finding.Range.Length + (int)finding.Category;
    }

    /// <summary>
    /// Создаёт модель находки Try-методом только с промежуточным кодом отказа.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_TryCode()
    {
        // Успешный путь не создаёт ни ошибки, ни ссылочной упаковки структуры.
        if (!PrimitiveCandidates.TryCreateFindingCode(
                _candidateRange,
                _category,
                out FindingCandidate finding,
                out byte failure))
        {
            OperationError error = PrimitiveCandidates.CreateFindingError(failure);

            throw new InvalidOperationException(
                $"Невозможный отказ TryCreateFindingCode на синтетических данных: {error.Code}.");
        }

        return finding.Range.Start + finding.Range.Length + (int)finding.Category;
    }

    /// <summary>
    /// Создаёт модель находки в специализированной неизменяемой структуре исхода.
    /// </summary>
    /// <returns>Наблюдаемая сумма полей созданной модели.</returns>
    [Benchmark]
    public long Create_Valid_Outcome()
    {
        // Явный исход хранит более крупную структуру значения, что позволяет измерить цену её копирования.
        FindingOutcome outcome = PrimitiveCandidates.CreateFindingOutcome(
            _candidateRange,
            _category);

        if (!outcome.TryGetValue(
            out FindingCandidate finding,
            out OperationError? error))
        {
            throw new InvalidOperationException(
                $"Невозможный отказ FindingOutcome на синтетических данных: {error?.Code}.");
        }

        return finding.Range.Start + finding.Range.Length + (int)finding.Category;
    }

    /// <summary>
    /// Создаёт находку с неизвестной категорией через публичную фабрику.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_UndefinedCategory_Result()
    {
        // Неизвестная категория при валидном диапазоне даёт отдельный код отказа.
        return Finding.Create(
            _range,
            (EntityCategory)999) switch
        {
            Finding => throw new InvalidOperationException("Невозможный успех Finding.Create с неизвестной категорией."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт находку с диапазоном по умолчанию через публичную фабрику.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа.</returns>
    [Benchmark]
    public long Create_DefaultRange_Result()
    {
        // Default-диапазон отклоняется до проверки категории и создаёт безопасную ошибку.
        return Finding.Create(
            default,
            _defaultCategory) switch
        {
            Finding => throw new InvalidOperationException("Невозможный успех Finding.Create с диапазоном по умолчанию."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт находку с диапазоном по умолчанию и неизвестной категорией одновременно.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и безопасного сообщения отказа диапазона.</returns>
    [Benchmark]
    public long Create_DefaultRangeAndUndefinedCategory_Result()
    {
        // При двух дефектах первым проверяется диапазон, поэтому возвращается код invalid_range.
        return Finding.Create(
            default,
            _unknownCategory) switch
        {
            Finding => throw new InvalidOperationException("Невозможный успех Finding.Create с двумя дефектами."),
            OperationError error => error.Code.Length + error.Message.Length
        };
    }

    /// <summary>
    /// Создаёт модель находки с неизвестной категорией Try-методом с полной ошибкой.
    /// </summary>
    /// <returns>Наблюдаемая сумма длины кода и сообщения отказа.</returns>
    [Benchmark]
    public long Create_UndefinedCategory_TryFullError()
    {
        // Полная ошибка категории создаётся только на редком отказе.
        if (PrimitiveCandidates.TryCreateFinding(
                _candidateRange,
                (EntityCategory)999,
                out _,
                out OperationError? error)
            || error is null)
        {
            throw new InvalidOperationException("Невозможный успех TryCreateFinding с неизвестной категорией.");
        }

        return error.Code.Length + error.Message.Length;
    }

    /// <summary>
    /// Создаёт модель находки с неизвестной категорией Try-методом только с кодом отказа.
    /// </summary>
    /// <returns>Наблюдаемый код нарушения правила.</returns>
    [Benchmark]
    public long Create_UndefinedCategory_TryCode()
    {
        // Для признака отказа достаточно промежуточного кода без материализации OperationError.
        if (PrimitiveCandidates.TryCreateFindingCode(
                _candidateRange,
                (EntityCategory)999,
                out _,
                out byte failure))
        {
            throw new InvalidOperationException("Невозможный успех TryCreateFindingCode с неизвестной категорией.");
        }

        return failure;
    }

    /// <summary>
    /// Проверяет поддерживаемую категорию через доменный Enum.IsDefined.
    /// </summary>
    /// <returns>Единица для допустимой категории.</returns>
    [Benchmark]
    public long ValidateCategory_EnumIsDefined()
    {
        // Категория читается из поля, чтобы проверка не была свёрнута в константу.
        return PrimitiveCandidates.IsCategoryDefinedByEnum(_category) ? 1L : 0L;
    }

    /// <summary>
    /// Проверяет поддерживаемую категорию явным switch.
    /// </summary>
    /// <returns>Единица для допустимой категории.</returns>
    [Benchmark]
    public long ValidateCategory_Switch()
    {
        // Сравнивается только способ проверки при том же значении и результате.
        return PrimitiveCandidates.IsCategoryDefinedBySwitch(_category) ? 1L : 0L;
    }

    /// <summary>
    /// Читает поля диапазона, переданного по значению.
    /// </summary>
    /// <returns>Сумма начала, длины и конца.</returns>
    [Benchmark]
    public long ReadRange_ByValue()
    {
        // Способ передачи структуры может влиять на копирование, если JIT не устранит его сам.
        return PrimitiveCandidates.SumRangeByValue(_range);
    }

    /// <summary>
    /// Читает поля диапазона, переданного по ссылке in.
    /// </summary>
    /// <returns>Сумма начала, длины и конца.</returns>
    [Benchmark]
    public long ReadRange_In()
    {
        // Семантика совпадает с передачей по значению, меняется только соглашение вызова.
        return PrimitiveCandidates.SumRangeIn(in _range);
    }
}

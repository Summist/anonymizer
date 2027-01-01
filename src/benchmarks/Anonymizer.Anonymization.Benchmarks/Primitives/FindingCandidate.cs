using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Контрольная модель находки той же формы и правил, что и доменный <see cref="Finding"/>.
/// </summary>
/// <remarks>
/// Модель используется только в стенде для сравнения способов возврата и не входит в продуктовый API.<br/>
/// Диапазон и категория проверяются в том же порядке, что и в доменной фабрике.
/// </remarks>
internal readonly record struct FindingCandidate
{
    /// <summary>
    /// Возвращает диапазон предполагаемых персональных данных.
    /// </summary>
    public RangeCandidate Range { get; }

    /// <summary>
    /// Возвращает категорию возможных персональных данных.
    /// </summary>
    public EntityCategory Category { get; }

    /// <summary>
    /// Создаёт модель находки из уже проверенных диапазона и категории.
    /// </summary>
    /// <param name="range">Проверенный диапазон.</param>
    /// <param name="category">Проверенная поддерживаемая категория.</param>
    private FindingCandidate(
        RangeCandidate range,
        EntityCategory category)
    {
        // Закрытый конструктор удерживает инварианты внутри фабрик и служебного конструктора стенда.
        Range = range;
        Category = category;
    }

    /// <summary>
    /// Создаёт модель находки с правилами доменного <see cref="Finding.Create"/>.
    /// </summary>
    /// <param name="range">Проверяемый диапазон модели.</param>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns>Успешная модель или ошибка невалидного диапазона либо неизвестной категории.</returns>
    public static Result<FindingCandidate, OperationError> Create(
        RangeCandidate range,
        EntityCategory category)
    {
        // Сначала проверяется диапазон, включая переполнение конца, чтобы приоритет отказа совпадал с доменом.
        if (!range.IsValid())
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон находки не инициализирован или имеет недопустимые координаты.");
        }

        // Неизвестное числовое значение категории отклоняется только после успешной проверки диапазона.
        if (!Enum.IsDefined(category))
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidCategory,
                "Категория находки не входит в поддерживаемый набор категорий.");
        }

        // Оба значения проверены, поэтому возвращаем модель по значению.
        return new FindingCandidate(
            range,
            category);
    }

    /// <summary>
    /// Создаёт модель из уже проверенных диапазона и категории без повторной валидации.
    /// </summary>
    /// <param name="range">Проверенный диапазон модели.</param>
    /// <param name="category">Проверенная поддерживаемая категория.</param>
    /// <returns>Модель находки.</returns>
    internal static FindingCandidate FromValidated(
        RangeCandidate range,
        EntityCategory category)
    {
        // Служебный конструктор нужен только кандидатам стенда после собственной проверки инвариантов.
        return new FindingCandidate(
            range,
            category);
    }
}

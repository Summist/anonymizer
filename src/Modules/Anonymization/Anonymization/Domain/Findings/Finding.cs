using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Domain.Findings;

/// <summary>
/// Представляет неизменяемого кандидата-находку: диапазон текста и категорию возможных персональных данных.
/// </summary>
/// <remarks>
/// Находка — это предположение алгоритма, которое пользователь позже подтверждает или отклоняет в ревью.<br/>
/// Она не хранит исходный текст или его значение: только глобальный диапазон и категорию, поэтому не может раскрыть ПДн<br/>
/// через своё текстовое представление. Идентификатор, статус ревью, уверенность и причина появятся в следующих срезах,<br/>
/// при развитии сценариев ревью.<br/>
/// Это неизменяемая структура-значение: она хранится в массиве или списке без отдельного объекта в куче, а равенство<br/>
/// выполняется по значению. Значение по умолчанию (<see langword="default"/>) невалидно: у него пустой диапазон<br/>
/// и неопределённая категория. Фабрика <see cref="Create"/> возвращает <c>Result&lt;Finding, OperationError&gt;</c><br/>
/// с <see cref="OperationError"/> для недопустимого диапазона или неизвестной категории, не выбрасывая исключений.<br/>
/// Границы диапазона относительно конкретного <see cref="SourceText"/> проверяются при валидации и чтении текста, а не в фабрике.
/// </remarks>
public readonly record struct Finding
{
    /// <summary>
    /// Возвращает диапазон текста, в котором алгоритм предполагает персональные данные.
    /// </summary>
    public TextRange Range { get; }

    /// <summary>
    /// Возвращает категорию возможных персональных данных.
    /// </summary>
    public EntityCategory Category { get; }

    /// <summary>
    /// Создаёт кандидата-находку с уже проверенными диапазоном и категорией.
    /// </summary>
    /// <param name="range">Проверенный диапазон текста.</param>
    /// <param name="category">Проверенная поддерживаемая категория сущности.</param>
    private Finding(TextRange range, EntityCategory category)
    {
        // Конструктор закрыт: снаружи находка создаётся только фабричным методом, проверяющим инварианты.
        Range = range;
        Category = category;
    }

    /// <summary>
    /// Создаёт кандидата-находку для диапазона и поддерживаемой категории.
    /// </summary>
    /// <param name="range">Непустой диапазон текста; значение по умолчанию недопустимо.</param>
    /// <param name="category">Категория из фиксированного набора <see cref="EntityCategory"/>.</param>
    /// <returns>
    /// <c>Result&lt;Finding, OperationError&gt;</c>: новый неизменяемый кандидат-находка или
    /// <see cref="OperationError"/> с кодом <see cref="AnonymizationErrorCodes.InvalidRange"/>
    /// для невалидного диапазона либо с кодом <see cref="AnonymizationErrorCodes.InvalidCategory"/>
    /// для значения вне объявленного набора категорий.
    /// </returns>
    /// <remarks>
    /// Фабрика не проверяет, помещается ли диапазон в конкретный текст и не разрезает ли он суррогатную пару:<br/>
    /// для этого нужен <see cref="SourceText"/>, которого у находки нет. Эти границы проверяют<br/>
    /// <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/>.<br/>
    /// Проверка диапазона также защищает от <see langword="default"/>, который структура может получить в обход конструктора.<br/>
    /// При нескольких нарушениях возвращается код первого проверенного правила. Сообщения отказов безопасны и не содержат<br/>
    /// координат, категорий или исходного текста.
    /// </remarks>
    public static Result<Finding, OperationError> Create(TextRange range, EntityCategory category)
    {
        // Обе точки входа используют одни правила. Только публичный метод упаковывает успех.
        if (TryCreate(
            range,
            category,
            out Finding value,
            out OperationError? error))
        {
            return value;
        }

        return error;
    }

    /// <summary>
    /// Проверяет вход и возвращает значение без упаковки для массового создания.
    /// </summary>
    /// <param name="range">Проверяемый диапазон текста.</param>
    /// <param name="category">Категория предполагаемой находки.</param>
    /// <param name="value">Созданная находка при успехе; иначе значение по умолчанию.</param>
    /// <param name="error">Безопасная причина отказа; null при успехе.</param>
    /// <returns>При успехе заполнено значение, иначе возвращается причина отказа.</returns>
    /// <remarks>
    /// Детекторы и обработчики массово создают находки без упаковки Result. Create возвращает
    /// union-результат с той же проверкой.
    /// </remarks>
    public static bool TryCreate(
        TextRange range,
        EntityCategory category,
        out Finding value,
        [NotNullWhen(false)] out OperationError? error)
    {
        // default(TextRange) и иное пустое значение дают Length <= 0; такая находка не указывает на место в тексте.
        if (range.Start < 0 || range.Length <= 0)
        {
            value = default;

            error = new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон находки не инициализирован или имеет недопустимые координаты.");

            return false;
        }

        // Неизвестное значение enum могло появиться из приведения числа.
        // Проверяем объявленный набор без дублирования перечня категорий.
        if (!Enum.IsDefined(category))
        {
            value = default;

            error = new OperationError(
                AnonymizationErrorCodes.InvalidCategory,
                "Категория находки не входит в поддерживаемый набор категорий.");

            return false;
        }

        // Оба значения проверены, поэтому создаём неизменяемую находку-значение.
        error = null;

        value = new Finding(range, category);

        return true;
    }
}

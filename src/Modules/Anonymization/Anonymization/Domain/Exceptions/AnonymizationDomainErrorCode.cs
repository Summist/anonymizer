namespace Anonymizer.Anonymization.Domain.Exceptions;

/// <summary>
/// Перечисляет коды нарушений доменных инвариантов модуля Anonymization.
/// </summary>
/// <remarks>
/// Числовые значения кодов являются внутренними для домена и не задают формат хранения или коды в маркерах.<br/>
/// Соответствия для персистентности и маркеров определяются отдельно на своих слоях.
/// </remarks>
public enum AnonymizationDomainErrorCode
{
    /// <summary>
    /// Диапазон текста не инициализирован, имеет недопустимые координаты или разрезает суррогатную пару.
    /// </summary>
    InvalidRange = 1,

    /// <summary>
    /// Диапазон выходит за пределы доступного окна текста.
    /// </summary>
    RangeOutOfBounds = 2,

    /// <summary>
    /// Категория сущности отсутствует в поддерживаемом наборе.
    /// </summary>
    InvalidCategory = 3
}

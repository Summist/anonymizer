namespace Anonymizer.Anonymization.Domain.Errors;

/// <summary>
/// Содержит стабильные коды ожидаемых отказов доменных правил модуля Anonymization.
/// </summary>
/// <remarks>
/// Коды входят в <see cref="Anonymizer.BuildingBlocks.Results.OperationError.Code"/> и не являются исключениями.<br/>
/// Строковые значения стабильны; переименование или изменение кода требует проверки consumers.
/// </remarks>
public static class AnonymizationErrorCodes
{
    /// <summary>
    /// Диапазон текста не инициализирован, имеет недопустимые координаты или разрезает суррогатную пару.
    /// </summary>
    public const string InvalidRange = "anonymization.invalid_range";

    /// <summary>
    /// Диапазон выходит за пределы доступного окна текста.
    /// </summary>
    public const string RangeOutOfBounds = "anonymization.range_out_of_bounds";

    /// <summary>
    /// Категория сущности отсутствует в поддерживаемом наборе.
    /// </summary>
    public const string InvalidCategory = "anonymization.invalid_category";

    /// <summary>
    /// Текст окна отсутствует (равен <see langword="null"/>).
    /// </summary>
    public const string InvalidText = "anonymization.invalid_text";
}

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Перечисляет безопасные коды отказов восстановления.
/// </summary>
public static class MarkerErrorCodes
{
    /// <summary>
    /// Маркер имеет некорректный формат или незавершён.
    /// </summary>
    public const string Malformed = "anonymization.marker_malformed";

    /// <summary>
    /// Маркер принадлежит другому проекту.
    /// </summary>
    public const string ForeignProject = "anonymization.marker_foreign_project";

    /// <summary>
    /// Для маркера нет записи каталога.
    /// </summary>
    public const string Unknown = "anonymization.marker_unknown";

    /// <summary>
    /// Маркер не прошёл проверку подлинности.
    /// </summary>
    public const string InvalidChecksum = "anonymization.marker_invalid_checksum";

    /// <summary>
    /// Каталог содержит некорректные или неподлинные записи.
    /// </summary>
    public const string InvalidCatalog = "anonymization.marker_invalid_catalog";

    /// <summary>
    /// При восстановлении результат превышает допустимую длину.
    /// </summary>
    public const string OutputTooLarge = "anonymization.marker_output_too_large";

    /// <summary>
    /// Невалидная или пересекающаяся выбранная находка.
    /// </summary>
    public const string InvalidSelection = "anonymization.marker_invalid_selection";

    /// <summary>
    /// Исходный текст уже содержит зарезервированный префикс.
    /// </summary>
    public const string Reserved = "anonymization.marker_reserved";

    /// <summary>
    /// Нельзя выделить новый номер для записи каталога.
    /// </summary>
    public const string CatalogExhausted = "anonymization.marker_catalog_exhausted";
}

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Содержит обработанный текст и полный каталог проекта после экспорта.
/// </summary>
/// <param name="Text">Текст с маркерами.</param>
/// <param name="Entries">Существующие и вновь созданные записи каталога.</param>
public sealed record MarkerExportResult(
    string Text,
    IReadOnlyList<MarkerEntry> Entries)
{
    /// <summary>
    /// Возвращает локальные координаты замены находок в исходном тексте.
    /// </summary>
    public IReadOnlyList<MarkerExportMatch> Matches { get; init; } = [];

    /// <summary>
    /// Возвращает безопасное описание без текста и записей.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerExportResult);
    }
}

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Представляет проверенную локальную замену исходной находки маркером.
/// </summary>
/// <param name="Start">Начало находки в исходном тексте UTF-16.</param>
/// <param name="Length">Длина находки в исходном тексте UTF-16.</param>
/// <param name="Marker">Созданный или повторно использованный маркер.</param>
public sealed record MarkerExportMatch(
    int Start,
    int Length,
    string Marker)
{
    /// <summary>
    /// Возвращает безопасное описание замены без её содержимого.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerExportMatch);
    }
}

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Представляет проверенную локальную замену маркера оригиналом.
/// </summary>
/// <param name="Start">Начало маркера в исходном тексте UTF-16.</param>
/// <param name="Length">Длина маркера в исходном тексте UTF-16.</param>
/// <param name="Original">Чувствительное значение для восстановления.</param>
public sealed record MarkerRestoreMatch(
    int Start,
    int Length,
    string Original)
{
    /// <summary>
    /// Возвращает безопасное описание без исходного значения.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerRestoreMatch);
    }
}

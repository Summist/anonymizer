namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Содержит результат атомарного восстановления текста.
/// При ошибке исходный текст сохраняется без изменений.
/// </summary>
/// <param name="Text">Результат восстановления или неизменённый текст при отказе.</param>
/// <param name="RestoredCount">Количество восстановленных вхождений.</param>
/// <param name="Errors">Безопасные стабильные коды отказов.</param>
public sealed record MarkerRestoreResult(
    string Text,
    int RestoredCount,
    IReadOnlyList<string> Errors)
{
    /// <summary>
    /// Возвращает локальные координаты замен только после полного успеха.
    /// </summary>
    public IReadOnlyList<MarkerRestoreMatch> Matches { get; init; } = [];

    /// <summary>
    /// Возвращает безопасное описание без текста и исходных значений.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerRestoreResult);
    }
}

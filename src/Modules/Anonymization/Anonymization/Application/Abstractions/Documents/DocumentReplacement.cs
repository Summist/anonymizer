namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Замена диапазона в указанных локальных координатах UTF-16 одного фрагмента.
/// </summary>
/// <param name="SegmentIndex">Индекс фрагмента.</param>
/// <param name="Start">Начало диапазона в единицах UTF-16.</param>
/// <param name="Length">Длина исходного диапазона в единицах UTF-16.</param>
/// <param name="Value">Новое значение, не предназначенное для журналирования.</param>
public sealed record DocumentReplacement(
    int SegmentIndex,
    int Start,
    int Length,
    string Value)
{
    /// <summary>
    /// Возвращает безопасное описание координат без содержимого документа.
    /// </summary>
    public override string ToString()
    {
        return $"DocumentReplacement {{ SegmentIndex = {SegmentIndex}, Start = {Start}, Length = {Length} }}";
    }
}

namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Текстовый фрагмент документа со стабильным индексом внутри его версии.
/// </summary>
/// <param name="Index">Индекс фрагмента.</param>
/// <param name="Text">Исходный текст, не предназначенный для журналирования.</param>
public sealed record DocumentTextSegment(
    int Index,
    string Text)
{
    /// <summary>
    /// Возвращает безопасное описание координат без содержимого документа.
    /// </summary>
    public override string ToString()
    {
        return $"DocumentTextSegment {{ Index = {Index} }}";
    }
}

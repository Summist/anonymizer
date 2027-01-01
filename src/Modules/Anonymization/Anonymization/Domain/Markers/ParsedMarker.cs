using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Содержит разобранные поля маркера до проверки подписи.
/// </summary>
internal readonly record struct ParsedMarker(
    string ProjectTag,
    EntityCategory Category,
    long Id,
    string Header,
    string Signature)
{
    /// <summary>
    /// Возвращает безопасное описание без содержимого маркера.
    /// </summary>
    public override string ToString()
    {
        return nameof(ParsedMarker);
    }
}

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Связывает подлинный маркер с оригиналом и категорией в каталоге проекта.
/// </summary>
/// <param name="Marker">Канонический Unicode-маркер.</param>
/// <param name="Original">Чувствительное исходное значение.</param>
/// <param name="Category">Категория значения.</param>
public sealed record MarkerEntry(
    string Marker,
    string Original,
    EntityCategory Category)
{
    /// <summary>
    /// Возвращает безопасное описание записи без её содержимого.
    /// </summary>
    public override string ToString()
    {
        return nameof(MarkerEntry);
    }
}

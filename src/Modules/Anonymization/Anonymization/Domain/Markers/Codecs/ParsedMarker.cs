using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Содержит разобранные поля маркера до проверки подписи.
/// </summary>
/// <param name="ProjectTag">Тег проекта или задания из заголовка.</param>
/// <param name="Category">Разобранная категория.</param>
/// <param name="Id">Положительный номер сущности.</param>
/// <param name="Header">Канонический заголовок без подписи.</param>
/// <param name="Signature">Разобранная шестнадцатеричная подпись, ещё не проверенная по ключу.</param>
/// <remarks>
/// Поля после синтаксического разбора ещё не аутентифицированы. Не воспринимайте их как доверенную запись
/// MarkerEntry до проверки контекста и подписи.
/// </remarks>
public readonly record struct ParsedMarker(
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

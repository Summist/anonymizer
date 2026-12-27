namespace Anonymizer.Identity.Application.Sessions;

/// <summary>
/// Задаёт абсолютный срок жизни серверной сессии, выпускаемой при входе.
/// </summary>
/// <remarks>
/// Срок принадлежит прикладной политике модуля и используется <c>SessionIssuer</c> при вызове<br/>
/// доменной фабрики <c>Session.Create</c>. Проверка действующей сессии не дублирует это значение:<br/>
/// <c>SessionValidator</c> применяет доменное правило <c>Session.IsActiveAt</c> к сохранённому сроку.
/// </remarks>
public static class SessionLifetime
{
    /// <summary>
    /// Возвращает абсолютный срок жизни новой серверной сессии: 12 часов без скользящего продления.
    /// </summary>
    public static readonly TimeSpan Default = TimeSpan.FromHours(12);
}

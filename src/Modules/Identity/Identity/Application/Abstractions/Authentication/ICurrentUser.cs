namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Предоставляет идентификаторы текущего аутентифицированного пользователя и его сессии.
/// </summary>
/// <remarks>
/// Application не знает об HTTP, <c>HttpContext</c> и <c>ClaimsPrincipal</c>: порт только отдаёт<br/>
/// идентификаторы, сформированные доверенным внешним слоем. В будущем HTTP-обработчик проверит<br/>
/// сессию через <see cref="ISessionValidator"/> и сформирует аутентифицированную личность;<br/>
/// до этого и при отсутствии или повреждении claims оба значения равны <see langword="null"/>.<br/>
/// Email, роль и другие данные профиля здесь намеренно не отдаются: сценарии читают<br/>
/// актуальное состояние из репозитория.
/// </remarks>
public interface ICurrentUser
{
    /// <summary>
    /// Возвращает идентификатор текущего аутентифицированного пользователя.
    /// </summary>
    Guid? UserId { get; }

    /// <summary>
    /// Возвращает идентификатор текущей серверной сессии.
    /// </summary>
    Guid? SessionId { get; }
}

using System.Security.Claims;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Содержит единые имена claims, которые читает <c>CurrentUser</c> и будет формировать будущий обработчик сессий.
/// </summary>
/// <remarks>
/// Константы принадлежат внешнему слою Infrastructure/Authentication и не проникают в Application и Domain.<br/>
/// Идентификатор пользователя использует стандартный <see cref="ClaimTypes.NameIdentifier"/>;<br/>
/// идентификатор текущей серверной сессии — отдельный согласованный claim <see cref="SessionId"/>.<br/>
/// Значения claims должны формироваться только доверенным кодом после проверки сессии через <c>ISessionValidator</c>.
/// </remarks>
public static class IdentityClaimTypes
{
    /// <summary>
    /// Имя claim с идентификатором аутентифицированного пользователя.
    /// </summary>
    public const string UserId = ClaimTypes.NameIdentifier;

    /// <summary>
    /// Имя claim с идентификатором проверенной серверной сессии.
    /// </summary>
    public const string SessionId = "session_id";
}

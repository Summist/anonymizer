using System.Security.Claims;

namespace Anonymizer.Identity.Infrastructure.Authentication;

/// <summary>
/// Содержит единые имена claims, которые читает <c>CurrentUser</c> и формирует доверенный обработчик сессий.
/// </summary>
/// <remarks>
/// Константы принадлежат внешнему слою Infrastructure/Authentication и не проникают в Application и Domain.<br/>
/// Идентификатор пользователя использует стандартный <see cref="ClaimTypes.NameIdentifier"/>;<br/>
/// идентификатор текущей серверной сессии — отдельный согласованный claim <see cref="SessionId"/>;<br/>
/// системная роль — стандартный <see cref="ClaimTypes.Role"/>.<br/>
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

    /// <summary>
    /// Имя claim с актуальной системной ролью аутентифицированного пользователя.
    /// </summary>
    /// <remarks>
    /// Совпадает со стандартным <see cref="ClaimTypes.Role"/>. Значение должно быть точным каноническим<br/>
    /// именем известной роли, сформированным доверенным кодом после проверки сессии.
    /// </remarks>
    public const string Role = ClaimTypes.Role;
}

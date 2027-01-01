using Anonymizer.BuildingBlocks.Extensions;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Предоставляет идентификаторы и системную роль текущего аутентифицированного пользователя.
/// </summary>
/// <remarks>
/// Application не знает об HTTP, <c>HttpContext</c> и <c>ClaimsPrincipal</c>: порт только отдаёт<br/>
/// доверенные значения, сформированные внешним слоем. В будущем HTTP-обработчик проверит сессию<br/>
/// через <see cref="ISessionValidator"/> и сформирует аутентифицированную личность; до этого и при<br/>
/// отсутствии или повреждении claims идентификаторы и роль равны <see langword="null"/>, а<br/>
/// <see cref="IsAuthenticated"/> — <see langword="false"/>. Роль отражает актуальную системную роль<br/>
/// из проверяемой сессии и используется для проверки системных разрешений; в критичных сценариях<br/>
/// актуальные активность и полномочия по-прежнему подтверждаются чтением данных из БД.
/// </remarks>
public interface ICurrentUser
{
    /// <summary>
    /// Возвращает идентификатор текущего аутентифицированного пользователя.
    /// </summary>
    /// <remarks>
    /// Корректный непустой идентификатор из доверенной основной личности либо <see langword="null"/>.<br/>
    /// Свойство читается независимо от остальных: отсутствие сессии или роли не скрывает пользователя.
    /// </remarks>
    Guid? UserId { get; }

    /// <summary>
    /// Возвращает идентификатор текущей серверной сессии.
    /// </summary>
    /// <remarks>
    /// Корректный непустой идентификатор из доверенной основной личности либо <see langword="null"/>.<br/>
    /// Свойство читается независимо от остальных значений.
    /// </remarks>
    Guid? SessionId { get; }

    /// <summary>
    /// Возвращает актуальную системную роль текущего пользователя.
    /// </summary>
    /// <remarks>
    /// Роль читается из единственного доверенного claim основной аутентифицированной личности.<br/>
    /// Отсутствующее, неизвестное, числовое или набранное в другом регистре имя, а также несколько<br/>
    /// role claims дают <see langword="null"/>.
    /// </remarks>
    UserRole? Role { get; }

    /// <summary>
    /// Возвращает признак полного доверенного контекста текущего пользователя.
    /// </summary>
    /// <remarks>
    /// <see langword="true"/> только при аутентифицированной основной личности с валидными<br/>
    /// идентификаторами пользователя и сессии и известной системной ролью. Отсутствующий или<br/>
    /// повреждённый контекст даёт <see langword="false"/> (fail closed).
    /// </remarks>
    bool IsAuthenticated { get; }

    /// <summary>
    /// Возвращает данные одной личности для одного решения о доступе. Адаптер запроса читает их за один проход.
    /// </summary>
    internal CurrentUserSnapshot Snapshot => IsAuthenticated
        ? new(
            UserId,
            SessionId,
            Role)
        : default;
}

/// <summary>
/// Содержит независимо прочитанные значения одной аутентифицированной личности.
/// </summary>
/// <param name="UserId">Идентификатор пользователя.</param>
/// <param name="SessionId">Идентификатор сессии.</param>
/// <param name="Role">Системная роль.</param>
internal readonly record struct CurrentUserSnapshot(
    Guid? UserId,
    Guid? SessionId,
    UserRole? Role)
{
    /// <summary>
    /// Возвращает роль только при наличии всех обязательных данных.
    /// </summary>
    public UserRole? AuthenticatedRole
    {
        get
        {
            // Для проверки доступа необходим непустой идентификатор пользователя.
            if (!UserId.TryGetNonEmpty(out _))
            {
                return null;
            }

            // Идентификатор сессии также должен быть задан и не быть пустым.
            if (!SessionId.TryGetNonEmpty(out _))
            {
                return null;
            }

            // Отсутствующая или неизвестная системная роль не даёт доступа.
            if (!Role.TryGetKnownRole(out UserRole role))
            {
                return null;
            }

            return role;
        }
    }
}

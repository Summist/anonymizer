using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Infrastructure.Authorization;

/// <summary>
/// Проверяет подтверждённую личность и системные разрешения текущего пользователя по его роли.
/// </summary>
/// <remarks>
/// Реализация scoped и зависит только от <see cref="ICurrentUser"/>: она не обращается к БД,<br/>
/// <c>HttpContext</c>, <c>UserManager</c> или другому состоянию запроса. Каждая проверка заново<br/>
/// читает текущего пользователя и сверяет полноту доверенного контекста; решения не кешируются,<br/>
/// поэтому смена роли видна со следующей проверки. Неполный или анонимный контекст, неизвестная роль,<br/>
/// пустое или незарегистрированное разрешение отклоняются (fail closed). Сами разрешения роли<br/>
/// определяет неизменяемая карта <see cref="RolePermissions"/>.
/// </remarks>
internal sealed class PermissionChecker : IPermissionChecker
{
    private readonly ICurrentUser _currentUser;

    /// <summary>
    /// Создаёт проверку разрешений над текущим пользователем запроса.
    /// </summary>
    /// <param name="currentUser">Источник доверенных идентификаторов и роли текущего пользователя.</param>
    /// <exception cref="ArgumentNullException"><paramref name="currentUser"/> равен <see langword="null"/>.</exception>
    public PermissionChecker(ICurrentUser currentUser)
    {
        // Проверяем зависимость до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(currentUser);
        _currentUser = currentUser;
    }

    /// <inheritdoc />
    public bool IsAuthenticated
    {
        get
        {
            // Полный контекст проверяется по одному снимку текущего пользователя без кеширования.
            return TryGetAuthenticatedRole(out _);
        }
    }

    /// <inheritdoc />
    public bool HasPermission(string permission)
    {
        // Неполный или анонимный контекст не получает разрешений независимо от запрошенного имени.
        if (!TryGetAuthenticatedRole(out UserRole role))
        {
            return false;
        }

        // Пустые и пробельные значения отклоняются до обращения к карте ролей.
        if (string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        // Итог определяет централизованная неизменяемая карта ролей с точным ordinal-сравнением.
        return RolePermissions.HasPermission(role, permission);
    }

    /// <summary>
    /// Проверяет полноту доверенного контекста и возвращает актуальную системную роль пользователя.
    /// </summary>
    /// <param name="role">Известная системная роль либо значение по умолчанию при неполном контексте.</param>
    /// <returns>
    /// <see langword="true"/>, если <see cref="ICurrentUser.IsAuthenticated"/> истинно, идентификаторы<br/>
    /// пользователя и сессии непусты, а роль входит в фиксированный набор; иначе <see langword="false"/>.
    /// </returns>
    private bool TryGetAuthenticatedRole(out UserRole role)
    {
        // Значение по умолчанию используется только при отказе и никогда не считается известной ролью.
        role = default;

        // Доверяем только явно подтверждённому контексту текущего пользователя.
        if (!_currentUser.IsAuthenticated)
        {
            return false;
        }

        // Идентификатор пользователя обязан быть непустым.
        if (_currentUser.UserId is not Guid userId || userId == Guid.Empty)
        {
            return false;
        }

        // Идентификатор сессии обязан быть непустым.
        if (_currentUser.SessionId is not Guid sessionId || sessionId == Guid.Empty)
        {
            return false;
        }

        // Роль должна быть известным членом фиксированного набора; неизвестное значение enum отклоняется.
        if (_currentUser.Role is not UserRole candidate || !UserRoleExtensions.TryGetRoleName(candidate, out _))
        {
            return false;
        }

        // Возвращаем проверенную роль для последующей проверки централизованной картой.
        role = candidate;
        return true;
    }
}

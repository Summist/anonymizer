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
    /// <summary>
    /// Источник доверенных данных текущего пользователя.
    /// </summary>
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
    public bool IsAuthenticated => _currentUser.Snapshot.AuthenticatedRole.HasValue;

    /// <inheritdoc />
    public bool HasPermission(string permission)
    {
        // Проверяем полноту контекста и разрешение по одному снимку без повторного чтения личности.
        return _currentUser.Snapshot.AuthenticatedRole is UserRole role
            && RolePermissions.HasPermission(
                role,
                permission);
    }
}

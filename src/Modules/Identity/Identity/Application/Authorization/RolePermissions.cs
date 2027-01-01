using System.Collections.Frozen;

using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Authorization;

/// <summary>
/// Определяет системные разрешения ролей Identity.
/// </summary>
public static class RolePermissions
{
    /// <summary>
    /// Все зарегистрированные разрешения, доступные администратору.
    /// </summary>
    private static readonly FrozenSet<string> _adminPermissions = new string[]
    {
        IdentityPermissions.Users.Read,
        IdentityPermissions.Users.Create,
        IdentityPermissions.Users.CreateAdmin,
        IdentityPermissions.Users.Deactivate,
        IdentityPermissions.Users.Activate,
        IdentityPermissions.Users.ChangeRole,
        IdentityPermissions.Sessions.ReadOthers,
        IdentityPermissions.Sessions.RevokeOthers
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Проверяет наличие зарегистрированного разрешения у указанной роли.
    /// </summary>
    /// <param name="role">Системная роль пользователя.</param>
    /// <param name="permission">Точное имя разрешения.</param>
    /// <returns>Признак наличия разрешения.</returns>
    public static bool HasPermission(
        UserRole role,
        string? permission)
    {
        if (role != UserRole.Admin || string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        return _adminPermissions.Contains(permission);
    }
}

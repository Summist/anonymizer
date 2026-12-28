using System.Collections.Frozen;

using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Authorization;

/// <summary>
/// Содержит централизованную неизменяемую карту системных ролей на разрешения Identity.
/// </summary>
/// <remarks>
/// Карта строится один раз при инициализации типа в <see cref="FrozenDictionary{TKey, TValue}"/> и<br/>
/// <see cref="FrozenSet{T}"/> и не изменяется во время работы. Сравнение имён разрешений — точное,<br/>
/// с учётом регистра (ordinal). Администратор получает все зарегистрированные известные разрешения<br/>
/// из <see cref="IdentityPermissions"/>; обычный пользователь — только предусмотренные для него<br/>
/// (сейчас ни одного). Неизвестная роль, неизвестное или пустое разрешение не разрешаются никому,<br/>
/// включая администратора. Карта не хранит решений по пользователям: смена роли вступает в силу<br/>
/// при следующей проверке.
/// </remarks>
public static class RolePermissions
{
    /// <summary>
    /// Общий пустой набор разрешений для неизвестной роли.
    /// </summary>
    private static readonly FrozenSet<string> _empty = Array.Empty<string>().ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Неизменяемый набор всех известных разрешений модуля Identity.
    /// </summary>
    private static readonly FrozenSet<string> _known = CreateKnownPermissions();

    /// <summary>
    /// Неизменяемое соответствие системных ролей и их разрешений.
    /// </summary>
    private static readonly FrozenDictionary<UserRole, FrozenSet<string>> _byRole = CreateRoleMap();

    /// <summary>
    /// Возвращает неизменяемый реестр всех известных зарегистрированных разрешений Identity.
    /// </summary>
    /// <value>Множество <see cref="FrozenSet{T}"/> со всеми константами <see cref="IdentityPermissions"/>.</value>
    public static FrozenSet<string> KnownPermissions => _known;

    /// <summary>
    /// Возвращает неизменяемый набор разрешений указанной системной роли.
    /// </summary>
    /// <param name="role">Значение перечисления системной роли.</param>
    /// <returns>
    /// <see cref="FrozenSet{T}"/> с разрешениями роли; для роли <see cref="UserRole.Admin"/> — все известные<br/>
    /// разрешения, для <see cref="UserRole.User"/> — предусмотренные для обычного пользователя (сейчас пусто),<br/>
    /// для неизвестного значения — пустое неизменяемое множество.
    /// </returns>
    public static FrozenSet<string> GetPermissions(UserRole role)
    {
        // Неизвестная роль не подменяется известной и не получает никаких разрешений.
        return _byRole.TryGetValue(role, out FrozenSet<string>? permissions) ? permissions : _empty;
    }

    /// <summary>
    /// Проверяет, разрешено ли указанной системной роли конкретное разрешение.
    /// </summary>
    /// <param name="role">Значение перечисления системной роли.</param>
    /// <param name="permission">Точное имя разрешения; пустые и пробельные значения не разрешаются.</param>
    /// <returns>
    /// <see langword="true"/> только для известной роли, содержащей зарегистрированное разрешение<br/>
    /// с точным ordinal-совпадением; иначе <see langword="false"/>.
    /// </returns>
    public static bool HasPermission(UserRole role, string? permission)
    {
        // Пустое, пробельное или незарегистрированное разрешение не выдаётся даже администратору.
        if (string.IsNullOrWhiteSpace(permission) || !_known.Contains(permission))
        {
            return false;
        }

        // Итог определяет только неизменяемый набор разрешений известной роли.
        return _byRole.TryGetValue(role, out FrozenSet<string>? permissions) && permissions.Contains(permission);
    }

    /// <summary>
    /// Создаёт реестр всех известных зарегистрированных разрешений Identity.
    /// </summary>
    /// <returns>Неизменяемое множество всех констант <see cref="IdentityPermissions"/> с ordinal-сравнением.</returns>
    private static FrozenSet<string> CreateKnownPermissions()
    {
        // Реестр перечисляет все объявленные разрешения; полноту состава проверяют unit-тесты.
        string[] allPermissions =
        [
            IdentityPermissions.Users.Read,
            IdentityPermissions.Users.Create,
            IdentityPermissions.Users.CreateAdmin,
            IdentityPermissions.Users.Deactivate,
            IdentityPermissions.Users.Activate,
            IdentityPermissions.Users.ChangeRole,
            IdentityPermissions.Sessions.ReadOthers,
            IdentityPermissions.Sessions.RevokeOthers
        ];

        // Замораживаем реестр, чтобы его нельзя было расширить во время работы.
        return allPermissions.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Создаёт неизменяемое соответствие системных ролей их наборам разрешений.
    /// </summary>
    /// <returns>Замороженный словарь, где каждая известная роль явно сопоставлена неизменяемому набору.</returns>
    private static FrozenDictionary<UserRole, FrozenSet<string>> CreateRoleMap()
    {
        // Администратор получает весь реестр известных разрешений, обычный пользователь — только явно предусмотренные.
        var map = new Dictionary<UserRole, FrozenSet<string>>
        {
            [UserRole.Admin] = _known,
            [UserRole.User] = _empty
        };

        // Замораживаем словарь: после инициализации карта не изменяется и не зависит от внешнего состояния.
        return map.ToFrozenDictionary();
    }
}

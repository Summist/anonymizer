namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Перечисляет фиксированные системные роли локального режима.
/// </summary>
/// <remarks>
/// Имена значений совпадают с именами ролей, которые ASP.NET Core Identity хранит<br/>
/// в таблице <c>identity.roles</c>.<br/>
/// Создание роли по значению enum и обратное разбирание имени выполняют
/// <see cref="Role.Create(UserRole)"/> и<br/>
/// <see cref="UserRoleExtensions.TryParseRoleName(string?, out UserRole)"/> через константы <c>nameof</c>.
/// </remarks>
public enum UserRole
{
    /// <summary>
    /// Администратор с полным доступом к системе и данным.
    /// </summary>
    Admin = 1,

    /// <summary>
    /// Обычный пользователь, работающий с проектами по предоставленным правам.
    /// </summary>
    User = 2
}

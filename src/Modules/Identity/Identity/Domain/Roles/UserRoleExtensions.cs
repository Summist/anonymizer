using Anonymizer.Identity.Domain.Exceptions;

namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Сопоставляет фиксированные роли <see cref="UserRole"/> с их строковыми именами в ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Сопоставление использует константы <c>nameof</c> и явный <c>switch</c>, поэтому не вызывает<br/>
/// <see cref="Enum.ToString()"/> и не зависит от культуры.<br/>
/// Имена ролей в БД и Identity задаются членами enum; переименование члена требует миграции данных.
/// </remarks>
public static class UserRoleExtensions
{
    /// <summary>
    /// Возвращает строковое имя роли для хранения в Identity и передачи в API.
    /// </summary>
    /// <param name="role">Роль пользователя.</param>
    /// <returns>Имя роли: <c>Admin</c> или <c>User</c>.</returns>
    /// <exception cref="IdentityDomainException">
    /// Значение <paramref name="role"/> не определено в <see cref="UserRole"/>;<br/>
    /// код ошибки — <see cref="IdentityDomainErrorCode.InvalidRole"/>.
    /// </exception>
    public static string ToRoleName(this UserRole role)
    {
        // Явное сопоставление с константами nameof не аллоцирует строку и проверяет все известные роли.
        return role switch
        {
            UserRole.Admin => nameof(UserRole.Admin),
            UserRole.User => nameof(UserRole.User),
            _ => throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidRole,
                "Роль не входит в фиксированный набор системных ролей.")
        };
    }

    /// <summary>
    /// Разбирает строковое имя роли, полученное из Identity или БД, без <see cref="Enum.Parse(Type, string)"/>.
    /// </summary>
    /// <param name="roleName">Строковое имя роли.</param>
    /// <param name="role">Разобранная роль или значение по умолчанию, если имя не распознано.</param>
    /// <returns><see langword="true"/>, если имя соответствует известной роли; иначе <see langword="false"/>.</returns>
    public static bool TryParseRoleName(string? roleName, out UserRole role)
    {
        // Сравниваем имя с теми же константами nameof; регистр должен совпадать с именами ролей Identity.
        switch (roleName)
        {
            case nameof(UserRole.Admin):
                role = UserRole.Admin;
                return true;
            case nameof(UserRole.User):
                role = UserRole.User;
                return true;
            default:
                role = default;
                return false;
        }
    }
}

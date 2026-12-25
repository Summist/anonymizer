namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Разбирает строковые имена фиксированных ролей <see cref="UserRole"/> в ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Сопоставление использует константы <c>nameof</c> и явный <c>switch</c>, поэтому не вызывает<br/>
/// <see cref="Enum.ToString()"/> и не зависит от культуры.<br/>
/// Имена ролей в БД и Identity задаются членами enum; переименование члена требует миграции данных.<br/>
/// Обратное преобразование известной роли в строку выполняет <see cref="Role.Create(UserRole)"/>.
/// </remarks>
public static class UserRoleExtensions
{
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

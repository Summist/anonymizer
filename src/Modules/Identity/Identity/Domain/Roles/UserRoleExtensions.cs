namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Проверяет фиксированные системные роли и преобразует их строковые имена в ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Сопоставление использует константы <c>nameof</c> и явный <c>switch</c>, поэтому не вызывает<br/>
/// <see cref="Enum.ToString()"/> и не зависит от культуры.<br/>
/// Имена ролей в БД и Identity задаются членами enum; переименование члена требует миграции данных.<br/>
/// Обратное преобразование известной роли в строку выполняет <see cref="TryGetRoleName(UserRole, out string)"/>.
/// </remarks>
public static class UserRoleExtensions
{
    /// <summary>
    /// Возвращает точное исходное имя известной системной роли для сохранения в Identity.
    /// </summary>
    /// <param name="role">Значение перечисления системной роли.</param>
    /// <param name="roleName">
    /// Точное имя роли из <c>nameof</c> для известного значения или пустая строка для неизвестного.
    /// </param>
    /// <returns><see langword="true"/>, если роль входит в фиксированный набор; иначе <see langword="false"/>.</returns>
    /// <remarks>
    /// Преобразование не использует <see cref="Enum.ToString()"/> и не зависит от культуры.<br/>
    /// Неизвестное или составное значение enum возвращает <see langword="false"/> без исключения.
    /// </remarks>
    public static bool TryGetRoleName(
        this UserRole role,
        out string roleName)
    {
        // Сопоставляем только допустимые члены фиксированного набора через константы nameof.
        switch (role)
        {
            case UserRole.Admin:
                roleName = nameof(UserRole.Admin);
                return true;
            case UserRole.User:
                roleName = nameof(UserRole.User);
                return true;
            default:
                // Неизвестное значение не подменяем допустимой ролью и возвращаем пустое имя.
                roleName = string.Empty;
                return false;
        }
    }

    /// <summary>
    /// Разбирает строковое имя роли, полученное из Identity или БД, без <see cref="Enum.Parse(Type, string)"/>.
    /// </summary>
    /// <param name="roleName">Строковое имя роли.</param>
    /// <param name="role">Разобранная роль или значение по умолчанию, если имя не распознано.</param>
    /// <returns><see langword="true"/>, если имя соответствует известной роли; иначе <see langword="false"/>.</returns>
    public static bool TryParseRoleName(
        this string? roleName,
        out UserRole role)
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

    /// <summary>
    /// Проверяет, входит ли роль в фиксированный набор системных ролей.
    /// </summary>
    /// <param name="role">Проверяемая системная роль.</param>
    /// <returns>Признак известной системной роли.</returns>
    public static bool IsKnown(this UserRole role)
    {
        return role.TryGetRoleName(out _);
    }

    /// <summary>
    /// Получает известную системную роль из nullable значения.
    /// </summary>
    /// <param name="value">Проверяемая роль или отсутствие значения.</param>
    /// <param name="role">Известная роль при успехе; иначе значение по умолчанию.</param>
    /// <returns>Признак наличия известной системной роли.</returns>
    public static bool TryGetKnownRole(
        this UserRole? value,
        out UserRole role)
    {
        if (value is UserRole candidate && candidate.IsKnown())
        {
            role = candidate;

            return true;
        }

        role = default;

        return false;
    }

    /// <summary>
    /// Получает единственную известную системную роль из списка имён.
    /// </summary>
    /// <param name="roleNames">Имена назначенных системных ролей.</param>
    /// <param name="role">Единственная известная роль при успехе; иначе значение по умолчанию.</param>
    /// <returns>Признак наличия ровно одной известной системной роли.</returns>
    public static bool TryGetSingleRole(
        this IReadOnlyList<string?> roleNames,
        out UserRole role)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        if (roleNames.Count != 1)
        {
            role = default;

            return false;
        }

        return roleNames[0].TryParseRoleName(out role);
    }
}

using Anonymizer.Identity.Domain.Exceptions;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Представляет роль пользователя в ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Роль хранится в таблице <c>identity.roles</c>; допустимые встроенные роли перечисляет<br/>
/// <see cref="UserRole"/>.<br/>
/// Экземпляр создаётся только фабричным методом <see cref="Create"/>, а имя и нормализованное<br/>
/// имя выводятся из <see cref="UserRole"/> через <see cref="UserRoleExtensions.ToRoleName"/>.<br/>
/// Публичные сеттеры унаследованы от <see cref="IdentityRole{TKey}"/> и нужны EF Core и<br/>
/// ASP.NET Core Identity для материализации и обновления конкурентности.
/// </remarks>
public sealed class Role : IdentityRole<Guid>
{
    /// <summary>
    /// Создаёт пустую роль для материализации EF Core и Identity.
    /// </summary>
    private Role()
    {
        // Конструктор закрыт: снаружи роль создаётся только через фабричный метод, проверяющий инварианты.
    }

    /// <summary>
    /// Создаёт роль для одной из фиксированных системных ролей.
    /// </summary>
    /// <param name="role">Допустимая системная роль.</param>
    /// <returns>Новая роль с идентификатором версии 7 и заполненными полями Identity.</returns>
    /// <exception cref="IdentityDomainException">
    /// Значение <paramref name="role"/> не входит в фиксированный набор <see cref="UserRole"/>;<br/>
    /// код ошибки — <see cref="IdentityDomainErrorCode.InvalidRole"/>.
    /// </exception>
    public static Role Create(UserRole role)
    {
        // Имя и нормализованное имя выводятся из enum; неизвестная роль отклоняется единой проверкой ToRoleName.
        string roleName = role.ToRoleName();
        return new Role
        {
            Id = Guid.CreateVersion7(),
            Name = roleName,
            NormalizedName = roleName.ToUpperInvariant(),
            ConcurrencyStamp = Guid.NewGuid().ToString()
        };
    }
}

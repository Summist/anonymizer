using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Domain.Roles;

/// <summary>
/// Представляет роль пользователя в ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Роль хранится в таблице <c>identity.roles</c>; допустимые встроенные роли перечисляет<br/>
/// <see cref="UserRole"/>.<br/>
/// Экземпляр создаётся только фабричным методом <see cref="Create"/>; имя и нормализованное имя<br/>
/// выводятся из <see cref="UserRole"/> через константы <c>nameof</c>.<br/>
/// Неизвестное значение enum возвращается ожидаемым отказом <see cref="OperationError"/>.<br/>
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
        // Конструктор закрыт: снаружи роль создаётся только через фабричный метод, проверяющий допустимость роли.
    }

    /// <summary>
    /// Создаёт роль для одной из фиксированных системных ролей.
    /// </summary>
    /// <param name="role">Допустимая системная роль.</param>
    /// <returns>
    /// <c>Result&lt;Role, OperationError&gt;</c>: новая роль с идентификатором версии 7 и заполненными полями Identity<br/>
    /// или <see cref="OperationError"/> с кодом <see cref="IdentityErrorCodes.InvalidRole"/>.
    /// </returns>
    /// <remarks>
    /// Неизвестное значение <see cref="UserRole"/> возвращается вариантом отказа и не выражается исключением.<br/>
    /// Имя и нормализованное имя выводятся из enum через константы <c>nameof</c> без <c>Enum.ToString()</c>.
    /// </remarks>
    public static Result<Role, OperationError> Create(UserRole role)
    {
        // Сопоставляем enum с именем роли через nameof; неизвестное значение даёт null без исключения.
        string? roleName = role switch
        {
            UserRole.Admin => nameof(UserRole.Admin),
            UserRole.User => nameof(UserRole.User),
            _ => null
        };

        // Неизвестная роль возвращается ожидаемым отказом, а не бросается исключением.
        if (roleName is null)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidRole,
                "Роль не входит в фиксированный набор системных ролей.");
        }

        // Создаём роль с детерминированным именем и нормализованным именем в верхнем регистре.
        return new Role
        {
            Id = Guid.CreateVersion7(),
            Name = roleName,
            NormalizedName = roleName.ToUpperInvariant(),
            ConcurrencyStamp = Guid.NewGuid().ToString()
        };
    }
}

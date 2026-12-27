using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Users.Profiles;

/// <summary>
/// Содержит безопасный снимок данных пользователя для сценариев Application.
/// </summary>
/// <param name="Id">Идентификатор пользователя.</param>
/// <param name="Email">Email пользователя; персональные данные, не выводимые в строковое представление.</param>
/// <param name="Username">Username пользователя; персональные данные, не выводимые в строковое представление.</param>
/// <param name="Role">Системная роль пользователя.</param>
/// <param name="FirstName">Имя пользователя; персональные данные, не выводимые в строковое представление.</param>
/// <param name="LastName">Фамилия пользователя; персональные данные, не выводимые в строковое представление.</param>
/// <param name="Patronymic">Отчество пользователя или <see langword="null"/>; персональные данные.</param>
/// <remarks>
/// Это application DTO, а не доменная сущность и не HTTP-модель: наружу данные попадают<br/>
/// только после преобразования в модель ответа Presentation. Снимок не содержит валидации<br/>
/// и доменных правил: сценарий сам проверяет состояние пользователя и только затем создаёт DTO.<br/>
/// В снимок не входят хеш пароля, security stamp и служебные поля Identity.<br/>
/// Email, username и ФИО являются персональными данными и намеренно не выводятся в <see cref="ToString"/>.
/// </remarks>
public sealed record UserDto(
    Guid Id,
    string Email,
    string Username,
    UserRole Role,
    string FirstName,
    string LastName,
    string? Patronymic)
{
    /// <summary>
    /// Возвращает строковое представление снимка без email, username и ФИО.
    /// </summary>
    /// <returns>Строка с идентификатором и ролью пользователя.</returns>
    /// <remarks>
    /// Персональные данные намеренно не включаются, чтобы они не попали в логи<br/>
    /// или сообщения об ошибках при случайном выводе объекта.
    /// </remarks>
    public override string ToString()
    {
        // Выводим только идентификатор и роль: остальные поля являются персональными данными.
        return $"{nameof(UserDto)} {{ Id = {Id}, Role = {Role} }}";
    }
}

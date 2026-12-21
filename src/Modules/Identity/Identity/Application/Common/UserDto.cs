using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Common;

/// <summary>
/// Содержит безопасный снимок данных пользователя для сценариев Application.
/// </summary>
/// <param name="Id">Идентификатор пользователя.</param>
/// <param name="Email">Email пользователя; персональные данные, не выводимые в строковое представление.</param>
/// <param name="Role">Системная роль пользователя.</param>
/// <remarks>
/// Это application DTO, а не доменная сущность и не HTTP-модель: наружу данные попадают<br/>
/// только после преобразования в модель ответа Presentation. Снимок не содержит валидации<br/>
/// и доменных правил: сценарий сам проверяет состояние пользователя и только затем создаёт DTO.<br/>
/// В снимок не входят хеш пароля, security stamp и служебные поля Identity.
/// </remarks>
public sealed record UserDto(Guid Id, string Email, UserRole Role)
{
    /// <summary>
    /// Возвращает строковое представление снимка без email.
    /// </summary>
    /// <returns>Строка с идентификатором и ролью пользователя.</returns>
    /// <remarks>
    /// Email намеренно не включается, чтобы персональные данные не попали в логи<br/>
    /// или сообщения об ошибках при случайном выводе объекта.
    /// </remarks>
    public override string ToString()
    {
        // Выводим только идентификатор и роль: email является персональными данными.
        return $"{nameof(UserDto)} {{ Id = {Id}, Role = {Role} }}";
    }
}

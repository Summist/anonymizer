
namespace Anonymizer.Identity.Application.Users.Profiles;

/// <summary>
/// Указывает причину, по которой сохранённый или прочитанный профиль пользователя непригоден для DTO.
/// </summary>
/// <remarks>
/// Нарушение относится к данным профиля, а не к введённому пользователем вводу, и не содержит персональных данных.<br/>
/// Сценарии сами переводят причину в собственный бизнес-исход: Setup — в <c>InitialSetupFailed</c>,<br/>
/// Login — в <c>LoginResult.InvalidCredentials</c>, GetCurrentUser — в <c>GetCurrentUserResult.ProfileUnavailable</c>.<br/>
/// Register и CreateUser считают нарушение профиля только что созданной валидной записи нарушением контракта инфраструктуры.
/// </remarks>
public enum UserProfileViolation
{
    /// <summary>
    /// Набор ролей не содержит ровно одну известную роль.
    /// </summary>
    InvalidRoleSet = 1,

    /// <summary>
    /// Email отсутствует, превышает допустимую длину или имеет недопустимый формат.
    /// </summary>
    InvalidEmail = 2,

    /// <summary>
    /// Username отсутствует, неверной длины или содержит недопустимые символы.
    /// </summary>
    InvalidUsername = 3,

    /// <summary>
    /// Имя отсутствует, слишком длинное или содержит недопустимые символы.
    /// </summary>
    InvalidFirstName = 4,

    /// <summary>
    /// Фамилия отсутствует, слишком длинная или содержит недопустимые символы.
    /// </summary>
    InvalidLastName = 5,

    /// <summary>
    /// Отчество слишком длинное или содержит недопустимые символы.
    /// </summary>
    InvalidPatronymic = 6
}

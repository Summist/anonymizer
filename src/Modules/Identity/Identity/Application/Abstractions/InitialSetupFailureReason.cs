namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Перечисляет причины ожидаемого отказа при создании первого администратора.
/// </summary>
/// <remarks>
/// Код передаётся в <see cref="InitialSetupFailed"/> и не содержит персональных данных.<br/>
/// Технические сбои PostgreSQL и EF Core остаются исключениями и в этот перечень не входят.
/// </remarks>
public enum InitialSetupFailureReason
{
    /// <summary>
    /// Email не прошёл доменную проверку при создании учётной записи.
    /// </summary>
    InvalidEmail = 1,

    /// <summary>
    /// <c>UserManager</c> не смог создать учётную запись администратора.
    /// </summary>
    UserCreationFailed = 2,

    /// <summary>
    /// <c>UserManager</c> не смог назначить администратору роль <c>Admin</c>.
    /// </summary>
    RoleAssignmentFailed = 3,

    /// <summary>
    /// Username не прошёл доменную проверку длины или символов.
    /// </summary>
    InvalidUsername = 4,

    /// <summary>
    /// Имя не прошло доменную проверку обязательности, длины или символов.
    /// </summary>
    InvalidFirstName = 5,

    /// <summary>
    /// Фамилия не прошла доменную проверку обязательности, длины или символов.
    /// </summary>
    InvalidLastName = 6,

    /// <summary>
    /// Отчество не прошло доменную проверку длины или символов.
    /// </summary>
    InvalidPatronymic = 7
}

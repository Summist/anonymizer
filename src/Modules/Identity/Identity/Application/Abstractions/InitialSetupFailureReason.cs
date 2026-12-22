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
    RoleAssignmentFailed = 3
}

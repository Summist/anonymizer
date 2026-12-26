using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions.Services;

/// <summary>
/// Атомарно создаёт учётные записи по правилам самостоятельной и административной регистрации.
/// </summary>
/// <remarks>
/// Порт отделяет Application от EF Core, <c>UserManager</c>, транзакций и проверки актуальных полномочий.<br/>
/// Реализация в инфраструктуре сама открывает транзакцию, хеширует пароль через ASP.NET Core Identity,<br/>
/// проверяет точное имя целевой роли и фиксирует пользователя вместе с назначением роли.<br/>
/// Ожидаемые отказы возвращаются вариантами union-результатов; технические сбои и отмена пробрасываются.
/// </remarks>
public interface IUserRegistrationService
{
    /// <summary>
    /// Создаёт обычного пользователя после завершения первичной настройки.
    /// </summary>
    /// <param name="account">Нормализованные данные новой учётной записи и пароль в открытом виде.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="SelfRegistrationResult"/>: созданный <see cref="User"/> с ролью <c>User</c>,<br/>
    /// <see cref="SelfRegistrationResult.SetupRequired"/> при отсутствии пользователей,<br/>
    /// <see cref="RegistrationConflict"/> при дубле нормализованных email или username либо<br/>
    /// <see cref="RegistrationRoleUnavailable"/> при отсутствии или некорректном имени роли <c>User</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="account"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <remarks>
    /// Роль всегда равна <see cref="UserRole.User"/> и не передаётся вызывающим кодом.<br/>
    /// При любом ожидаемом отказе не сохраняются ни пользователь, ни назначение роли, ни сессия.
    /// </remarks>
    Task<SelfRegistrationResult> RegisterAsync(
        UserAccountInput account,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Создаёт пользователя с выбранной ролью от имени действующего активного администратора.
    /// </summary>
    /// <param name="administratorId">Идентификатор текущего пользователя из <c>ICurrentUser</c>.</param>
    /// <param name="account">Нормализованные данные новой учётной записи и пароль в открытом виде.</param>
    /// <param name="role">Запрошенная системная роль <see cref="UserRole.User"/> или <see cref="UserRole.Admin"/>.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="AdministrativeUserCreationResult"/>: созданный <see cref="User"/> с запрошенной ролью,<br/>
    /// <see cref="AdministrativeUserCreationResult.Forbidden"/> при отсутствии активной учётной записи<br/>
    /// с единственной ролью <c>Admin</c>, <see cref="RegistrationConflict"/> при дубле<br/>
    /// нормализованных email или username либо <see cref="RegistrationRoleUnavailable"/> при недоступной целевой роли.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="account"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="administratorId"/> равен <see cref="Guid.Empty"/> или значение <paramref name="role"/> неизвестно.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <remarks>
    /// Полномочия проверяются по актуальным данным БД внутри той же транзакции, что и создание пользователя.<br/>
    /// Сессия, cookie и автоматический вход не создаются; новый администратор сразу может выполнять эту команду.
    /// </remarks>
    Task<AdministrativeUserCreationResult> CreateAsAdministratorAsync(
        Guid administratorId,
        UserAccountInput account,
        UserRole role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Возвращает результат самостоятельной регистрации после атомарного создания учётной записи.
/// </summary>
/// <remarks>
/// Успешный исход содержит доменного <see cref="User"/> с ролью <c>User</c>;<br/>
/// общие типизированные ошибки не содержат персональных данных. Тип объявлен <see langword="readonly"/>.
/// </remarks>
public readonly union SelfRegistrationResult(
    User,
    SelfRegistrationResult.SetupRequired,
    RegistrationConflict,
    RegistrationRoleUnavailable)
{
    /// <summary>
    /// Указывает, что первичная настройка ещё не завершена и самостоятельная регистрация запрещена.
    /// </summary>
    /// <remarks>
    /// Возвращается, когда в системе ещё нет ни одного пользователя; запись не создаётся.
    /// </remarks>
    public sealed record SetupRequired;
}

/// <summary>
/// Возвращает результат административного создания пользователя после проверки полномочий и записи.
/// </summary>
/// <remarks>
/// Успешный исход содержит доменного <see cref="User"/> с запрошенной ролью;<br/>
/// общие типизированные ошибки не содержат персональных данных. Тип объявлен <see langword="readonly"/>.
/// </remarks>
public readonly union AdministrativeUserCreationResult(
    User,
    AdministrativeUserCreationResult.Forbidden,
    RegistrationConflict,
    RegistrationRoleUnavailable)
{
    /// <summary>
    /// Указывает, что вызывающий не является действующим активным администратором.
    /// </summary>
    /// <remarks>
    /// Вариант не раскрывает, отсутствует ли пользователь, деактивирован ли он или его набор ролей повреждён.<br/>
    /// Пользователь, назначение роли и сессия при этом не создаются.
    /// </remarks>
    public sealed record Forbidden;
}

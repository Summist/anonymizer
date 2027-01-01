using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;

namespace Anonymizer.Identity.Application.Features.CreateUser;

/// <summary>
/// Запрашивает создание пользователя действующим активным администратором с выбором роли.
/// </summary>
/// <remarks>
/// Команда содержит только нормализованный профиль, пароль и запрошенную роль <see cref="UserRole.User"/><br/>
/// или <see cref="UserRole.Admin"/>. Данные вызывающего администратора в команду не входят: они берутся<br/>
/// из <c>ICurrentUser</c> и проверяются по БД. Строковое представление не раскрывает персональные данные и пароль.
/// </remarks>
[RequirePermission(IdentityPermissions.Users.Create)]
public sealed record CreateUserCommand : UserAccountInput, ICommand<CreateUserResult>
{
    /// <summary>
    /// Создаёт команду административного создания пользователя с нормализованным профилем и выбранной ролью.
    /// </summary>
    /// <param name="email">Email нового пользователя; пробелы по краям удаляются.</param>
    /// <param name="username">Username нового пользователя; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль в открытом виде; значение не обрезается.</param>
    /// <param name="firstName">Имя нового пользователя; пробелы нормализуются.</param>
    /// <param name="lastName">Фамилия нового пользователя; пробелы нормализуются.</param>
    /// <param name="role">Запрошенная роль <see cref="UserRole.User"/> или <see cref="UserRole.Admin"/>.</param>
    /// <param name="patronymic">
    /// Необязательное отчество; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    public CreateUserCommand(
        string? email,
        string? username,
        string? password,
        string? firstName,
        string? lastName,
        UserRole role,
        string? patronymic = null)
        : base(
            email,
            username,
            password,
            firstName,
            lastName,
            patronymic)
    {
        // Роль сохраняем без подмены: допустимость значения проверяет валидатор и доменное правило.
        Role = role;
    }

    /// <summary>
    /// Возвращает запрошенную роль создаваемого пользователя.
    /// </summary>
    public UserRole Role { get; }
}

/// <summary>
/// Возвращает результат административного создания пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит безопасный снимок нового пользователя <see cref="UserDto"/> с запрошенной ролью.<br/>
/// Без пользовательского идентификатора возвращается <see cref="Unauthenticated"/>; вызывающий без действующих<br/>
/// полномочий активного администратора получает <see cref="Forbidden"/>. Дубль нормализованных email<br/>
/// или username даёт <see cref="RegistrationConflict"/>, недоступная целевая роль —<br/>
/// <see cref="RegistrationRoleUnavailable"/>. Ошибки входных данных находятся только во внешнем<br/>
/// <c>ValidationFailed</c> и не входят в бизнес-union. Тип объявлен <see langword="readonly"/>.
/// </remarks>
public readonly union CreateUserResult(
    UserDto,
    CreateUserResult.Unauthenticated,
    CreateUserResult.Forbidden,
    RegistrationConflict,
    RegistrationRoleUnavailable)
{
    /// <summary>
    /// Указывает, что вызывающий пользователь не аутентифицирован и его идентификатор отсутствует.
    /// </summary>
    /// <remarks>
    /// Исход возвращается до обращения к БД; права, профиль и существование записи не проверяются.
    /// </remarks>
    public sealed record Unauthenticated;

    /// <summary>
    /// Указывает, что вызывающий не является действующим активным администратором.
    /// </summary>
    /// <remarks>
    /// Вариант не раскрывает, отсутствует ли пользователь, деактивирован ли он или повреждён его набор ролей.<br/>
    /// Новый пользователь, назначение роли и сессия при этом не создаются.
    /// </remarks>
    public sealed record Forbidden;
}

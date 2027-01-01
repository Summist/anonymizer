using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;

namespace Anonymizer.Identity.Application.Features.Register;

/// <summary>
/// Запрашивает самостоятельную регистрацию обычного пользователя после завершения первичной настройки.
/// </summary>
/// <remarks>
/// Команда не содержит роль: сценарий всегда назначает <c>User</c>. Нормализацию email, username,<br/>
/// ФИО и сохранение пароля без изменений выполняет общий базовый тип данных учётной записи.<br/>
/// Строковое представление команды не раскрывает персональные данные и пароль.
/// </remarks>
[AllowAnonymous]
public sealed record RegisterCommand : UserAccountInput, ICommand<RegisterResult>
{
    /// <summary>
    /// Создаёт команду самостоятельной регистрации с нормализованными данными профиля.
    /// </summary>
    /// <param name="email">Email будущего пользователя; пробелы по краям удаляются.</param>
    /// <param name="username">Username будущего пользователя; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль в открытом виде; значение не обрезается.</param>
    /// <param name="firstName">Имя будущего пользователя; пробелы нормализуются.</param>
    /// <param name="lastName">Фамилия будущего пользователя; пробелы нормализуются.</param>
    /// <param name="patronymic">
    /// Необязательное отчество; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    public RegisterCommand(
        string? email,
        string? username,
        string? password,
        string? firstName,
        string? lastName,
        string? patronymic = null)
        : base(
            email,
            username,
            password,
            firstName,
            lastName,
            patronymic)
    {
        // Конструктор намеренно не принимает роль: самостоятельная регистрация всегда создаёт User.
    }
}

/// <summary>
/// Возвращает результат самостоятельной регистрации пользователя.
/// </summary>
/// <remarks>
/// Успешный исход содержит безопасный снимок созданного пользователя <see cref="UserDto"/> с ролью <c>User</c>.<br/>
/// До завершения первичной настройки возвращается <see cref="SetupRequired"/>; дубль нормализованных<br/>
/// email или username даёт <see cref="RegistrationConflict"/>, недоступная роль <c>User</c> —<br/>
/// <see cref="RegistrationRoleUnavailable"/>. Ошибки входных данных находятся только во внешнем<br/>
/// <c>ValidationFailed</c> и не входят в бизнес-union. Тип объявлен <see langword="readonly"/>.
/// </remarks>
public readonly union RegisterResult(
    UserDto,
    RegisterResult.SetupRequired,
    RegistrationConflict,
    RegistrationRoleUnavailable)
{
    /// <summary>
    /// Указывает, что первичная настройка ещё не завершена и самостоятельная регистрация недоступна.
    /// </summary>
    /// <remarks>
    /// Исход не создаёт пользователя, назначение роли или сессию и оставляет базу доступной для setup.
    /// </remarks>
    public sealed record SetupRequired;
}

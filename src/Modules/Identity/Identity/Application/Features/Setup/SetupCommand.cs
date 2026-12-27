using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Запрашивает создание первого администратора при первичной настройке Identity.
/// </summary>
/// <remarks>
/// Команда нормализует email и username (удаляет пробелы по краям), ФИО (удаляет пробелы<br/>
/// по краям и схлопывает повторные пробелы) и заменяет отсутствующие значения пустыми строками,<br/>
/// кроме необязательного отчества, которое становится <see langword="null"/>.<br/>
/// Пароль не обрезается и не логируется: строковое представление команды не раскрывает её данных.
/// </remarks>
[AllowAnonymous]
public sealed record SetupCommand : UserAccountInput, ICommand<SetupResult>
{
    /// <summary>
    /// Создаёт команду первичной настройки с нормализованными входными строками.
    /// </summary>
    /// <param name="email">Email будущего администратора; пробелы по краям удаляются.</param>
    /// <param name="username">Username будущего администратора; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль будущего администратора; значение не обрезается.</param>
    /// <param name="firstName">Имя будущего администратора; пробелы нормализуются.</param>
    /// <param name="lastName">Фамилия будущего администратора; пробелы нормализуются.</param>
    /// <param name="patronymic">
    /// Необязательное отчество; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    public SetupCommand(
        string? email,
        string? username,
        string? password,
        string? firstName,
        string? lastName,
        string? patronymic = null)
        : base(email, username, password, firstName, lastName, patronymic)
    {
        // Единую нормализацию профиля и пароля выполняет общий базовый тип команды создания пользователя.
    }
}

/// <summary>
/// Возвращает результат команды первичной настройки: создания первого администратора.
/// </summary>
/// <remarks>
/// Успешный исход содержит снимок созданного администратора <see cref="UserDto"/>;<br/>
/// если пользователи уже существуют, возвращается <see cref="SetupAlreadyInitialized"/>;<br/>
/// ожидаемый отказ сервиса даёт <see cref="InitialSetupFailed"/>.<br/>
/// Ошибки входных данных возвращаются снаружи конвейера значением <c>ValidationFailed</c> и не входят в бизнес-union.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed);

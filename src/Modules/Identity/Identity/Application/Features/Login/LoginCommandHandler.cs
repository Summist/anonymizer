using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.Login;

/// <summary>
/// Обрабатывает вход пользователя по email и паролю и делегирует выпуск серверной сессии порту.
/// </summary>
/// <remarks>
/// Бизнес-обработчик не выполняет FluentValidation: входной формат проверяет декоратор конвейера.<br/>
/// Сценарий находит пользователя, проверяет пароль через <see cref="IPasswordVerifier"/> (включая<br/>
/// фиктивную проверку для неизвестного email), активность учётной записи, набор ролей и сохранённый<br/>
/// профиль через общий <see cref="UserProfileMapper"/>, затем передаёт проверенный снимок владельца<br/>
/// в <see cref="ISessionIssuer"/>. Генерация токена, хеширование, создание сессии, транзакция<br/>
/// и срок её жизни находятся в инфраструктуре за портом.<br/>
/// Все ожидаемые отказы учётных данных возвращаются вариантом <see cref="LoginResult.InvalidCredentials"/><br/>
/// с внутренним текстом причины; Presentation показывает клиенту один безопасный ответ.<br/>
/// Технические сбои портов и выпуска сессии пробрасываются стандартными исключениями.
/// </remarks>
public sealed class LoginCommandHandler : ICommandHandler<LoginCommand, LoginResult>
{
    /// <summary>
    /// Репозиторий чтения учётных записей и их ролей.
    /// </summary>
    private readonly IUserRepository _users;

    /// <summary>
    /// Порт проверки пароля при входе.
    /// </summary>
    private readonly IPasswordVerifier _passwords;

    /// <summary>
    /// Порт выпуска и сохранения новой серверной сессии.
    /// </summary>
    private readonly ISessionIssuer _sessions;

    /// <summary>
    /// Создаёт обработчик команды входа.
    /// </summary>
    /// <param name="users">Порт чтения пользователя по email и его ролей.</param>
    /// <param name="passwords">Порт проверки пароля по сохранённому хешу.</param>
    /// <param name="sessions">Порт выпуска и атомарного сохранения серверной сессии.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public LoginCommandHandler(
        IUserRepository users,
        IPasswordVerifier passwords,
        ISessionIssuer sessions)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(passwords);
        ArgumentNullException.ThrowIfNull(sessions);

        // Сохраняем только прикладные порты: конкретные реализации подставляет DI-контейнер.
        _users = users;
        _passwords = passwords;
        _sessions = sessions;
    }

    /// <summary>
    /// Асинхронно проверяет учётные данные и запрашивает выпуск серверной сессии.
    /// </summary>
    /// <param name="command">Команда с email и паролем.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="LoginResult.Authenticated"/> с DTO пользователя, сырым токеном сессии и временем её истечения<br/>
    /// или <see cref="LoginResult.InvalidCredentials"/> с внутренней причиной при неизвестном email,<br/>
    /// неверном пароле, деактивации, неподтверждённой почте обычного пользователя, повреждённых данных или изменении учётных данных во время входа.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<LoginResult> HandleAsync(
        LoginCommand command,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до любых обращений к портам.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов не должен доходить до проверки учётных данных.
        cancellationToken.ThrowIfCancellationRequested();

        // Ищем пользователя по нормализованному email без учёта регистра на стороне адаптера.
        User? user = await _users
            .FindByEmailAsync(
                command.Email,
                cancellationToken)
            .ConfigureAwait(false);

        // Проверяем пароль всегда, чтобы неизвестный email тоже выполнял фиктивную проверку по времени.
        bool passwordMatches = await _passwords
            .VerifyAsync(
                user,
                command.Password,
                cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            // Не раскрываем клиенту, что email не найден; понятная причина остаётся для внутреннего лога.
            return new LoginResult.InvalidCredentials("Пользователь с указанным email не найден.");
        }

        if (!passwordMatches)
        {
            // Неверный пароль даёт тот же внешний отказ, что и неизвестный email.
            return new LoginResult.InvalidCredentials("Неверный пароль.");
        }

        if (!user.CanSignIn())
        {
            // Деактивированная учётная запись не получает сессию, даже если пароль верен.
            return new LoginResult.InvalidCredentials("Учётная запись деактивирована.");
        }

        // Читаем роли пользователя; проверку ровно одной известной роли и профиля выполнит общий маппер.
        IReadOnlyList<string> roleNames = await _users
            .GetRoleNamesAsync(
                user.Id,
                cancellationToken)
            .ConfigureAwait(false);

        // Общий маппер проверяет роли и сохранённый профиль; каждый исход читаем исчерпывающим switch expression.
        return UserProfileMapper.Map(
            user,
            roleNames) switch
        {
            // Успешный профиль продолжает вход выпуском и сохранением серверной сессии через порт.
            UserDto dto => await CompleteAuthenticationAsync(
                    dto,
                    user,
                    cancellationToken)
                .ConfigureAwait(false),

            // Разбираем причину отдельно, чтобы компилятор проверял полноту вариантов результата.
            UserProfileViolation violation => violation switch
            {
                UserProfileViolation.InvalidRoleSet => new LoginResult.InvalidCredentials(
                    "Учётная запись содержит некорректный набор ролей."),
                UserProfileViolation.InvalidEmail => new LoginResult.InvalidCredentials(
                    "Учётная запись не содержит email."),
                UserProfileViolation.InvalidUsername => new LoginResult.InvalidCredentials(
                    "Учётная запись не содержит username."),
                UserProfileViolation.InvalidFirstName => new LoginResult.InvalidCredentials(
                    "Учётная запись не содержит имени."),
                UserProfileViolation.InvalidLastName => new LoginResult.InvalidCredentials(
                    "Учётная запись не содержит фамилии."),
                UserProfileViolation.InvalidPatronymic => new LoginResult.InvalidCredentials(
                    "Учётная запись содержит некорректное отчество."),
                _ => throw new InvalidOperationException(
                    "UserProfileMapper вернул неизвестную причину отказа профиля.")
            }
        };
    }

    /// <summary>
    /// Делегирует выпуск серверной сессии порту и переводит его результат в бизнес-результат входа.
    /// </summary>
    /// <param name="dto">Проверенный и нормализованный снимок пользователя.</param>
    /// <param name="user">Снимок владельца на момент проверки пароля.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Успешный вход с токеном выпущенной сессии либо общий отказ при смене учётных данных.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    private async Task<LoginResult> CompleteAuthenticationAsync(
        UserDto dto,
        User user,
        CancellationToken cancellationToken)
    {
        if (dto.Role == UserRole.User && !user.EmailConfirmed)
        {
            return new LoginResult.InvalidCredentials("Электронная почта не подтверждена.");
        }

        // Инфраструктура сама создаёт сессию, проверяет SecurityStamp и фиксирует запись в транзакции.
        SessionIssueResult issueResult = await _sessions
            .IssueAsync(
                user,
                cancellationToken)
            .ConfigureAwait(false);

        // Исчерпывающе читаем безопасный результат порта: наружу не попадают EF-сущности и токен до фиксации.
        return issueResult switch
        {
            SessionIssueResult.Issued issued => new LoginResult.Authenticated(
                dto,
                issued.Token,
                issued.ExpiresAtUtc),
            SessionIssueResult.CredentialsChanged => new LoginResult.InvalidCredentials(
                "Учётные данные изменились во время входа.")
        };
    }
}

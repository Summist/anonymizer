using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Features.Login;

/// <summary>
/// Обрабатывает вход пользователя по email и паролю, создаёт серверную сессию и сохраняет её.
/// </summary>
/// <remarks>
/// Бизнес-обработчик не выполняет FluentValidation: входной формат проверяет декоратор конвейера.<br/>
/// Сценарий находит пользователя, проверяет пароль через<br/>
/// <see cref="IPasswordVerifier"/> (включая фиктивную проверку для неизвестного email),<br/>
/// активность учётной записи, набор ролей и сохранённый профиль через общий <see cref="UserProfileMapper"/>, затем выпускает<br/>
/// непрозрачный токен и создаёт сессию с абсолютным сроком 12 часов.<br/>
/// Все ожидаемые отказы учётных данных возвращаются вариантом <see cref="LoginResult.InvalidCredentials"/><br/>
/// с внутренним текстом причины; Presentation показывает клиенту один безопасный ответ.<br/>
/// Технические сбои портов и сохранения пробрасываются стандартными исключениями.
/// </remarks>
public sealed class LoginCommandHandler : ICommandHandler<LoginCommand, LoginResult>
{
    private static readonly TimeSpan _sessionLifetime = TimeSpan.FromHours(12);

    private readonly IUserRepository _users;
    private readonly IPasswordVerifier _passwords;
    private readonly ISessionTokenService _tokens;
    private readonly ISessionRepository _sessions;
    private readonly IIdentityUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды входа.
    /// </summary>
    /// <param name="users">Порт чтения пользователя по email и его ролей.</param>
    /// <param name="passwords">Порт проверки пароля по сохранённому хешу.</param>
    /// <param name="tokens">Порт выпуска сырых токенов и вычисления их хеша.</param>
    /// <param name="sessions">Репозиторий серверных сессий.</param>
    /// <param name="unitOfWork">Порт сохранения изменений контекста Identity.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания сессии.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public LoginCommandHandler(
        IUserRepository users,
        IPasswordVerifier passwords,
        ISessionTokenService tokens,
        ISessionRepository sessions,
        IIdentityUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(passwords);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порты и источник времени: конкретные реализации подставляет DI-контейнер.
        _users = users;
        _passwords = passwords;
        _tokens = tokens;
        _sessions = sessions;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Асинхронно проверяет учётные данные, создаёт и сохраняет серверную сессию.
    /// </summary>
    /// <param name="command">Команда с email и паролем.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="LoginResult.Authenticated"/> с DTO пользователя, сырым токеном сессии и временем её истечения<br/>
    /// или <see cref="LoginResult.InvalidCredentials"/> с внутренней причиной при неизвестном email,<br/>
    /// неверном пароле, деактивации или повреждённых данных.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Доменная фабрика сессии отклонила хеш токена или идентификатор пользователя, что нарушает контракт портов.
    /// </exception>
    public async Task<LoginResult> HandleAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до любых обращений к портам.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов не должен доходить до проверки учётных данных.
        cancellationToken.ThrowIfCancellationRequested();

        // Ищем пользователя по нормализованному email без учёта регистра на стороне адаптера.
        User? user = await _users.FindByEmailAsync(command.Email, cancellationToken).ConfigureAwait(false);

        // Проверяем пароль всегда, чтобы неизвестный email тоже выполнял фиктивную проверку по времени.
        bool passwordMatches = await _passwords
            .VerifyAsync(user, command.Password, cancellationToken)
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
            .GetRoleNamesAsync(user.Id, cancellationToken)
            .ConfigureAwait(false);

        // Общий маппер проверяет роли и сохранённый профиль; каждый исход читаем исчерпывающим switch expression.
        return UserProfileMapper.Map(user, roleNames) switch
        {
            // Успешный профиль продолжает вход выпуском и сохранением серверной сессии.
            UserDto dto => await CompleteAuthenticationAsync(dto, user.Id, cancellationToken).ConfigureAwait(false),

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
    /// Выпускает серверную сессию для проверенного профиля и сохраняет её через <see cref="IIdentityUnitOfWork"/>.
    /// </summary>
    /// <param name="dto">Проверенный и нормализованный снимок пользователя.</param>
    /// <param name="userId">Идентификатор владельца создаваемой сессии.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Успешный бизнес-результат с безопасным DTO, сырым токеном и временем истечения сессии.</returns>
    /// <exception cref="InvalidOperationException">
    /// Доменная фабрика сессии отклонила хеш токена или идентификатор пользователя, что нарушает контракт портов.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    private async Task<LoginResult> CompleteAuthenticationAsync(
        UserDto dto,
        Guid userId,
        CancellationToken cancellationToken)
    {
        // Выпускаем сырой токен и сохраняем в БД только его хеш.
        string sessionToken = _tokens.Issue();
        string tokenHash = _tokens.Hash(sessionToken);
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();
        Result<Session, OperationError> sessionResult = Session.Create(
            userId,
            tokenHash,
            createdAtUtc,
            _sessionLifetime);

        // Исчерпывающе читаем результат доменной фабрики: отказ здесь означает нарушение контракта портов.
        Session session = sessionResult switch
        {
            Session created => created,
            OperationError error => throw new InvalidOperationException(
                $"Не удалось выпустить серверную сессию входа: {error.Code}.")
        };

        // Добавляем сессию в контекст и сохраняем её; технические сбои пробрасываются на границу.
        await _sessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
        await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Возвращаем безопасный снимок; Presentation возьмёт из него DTO для JSON и сырой токен для cookie.
        return new LoginResult.Authenticated(
            dto,
            sessionToken,
            session.ExpiresAtUtc);
    }
}

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет бизнес-сценарий входа на уровне Application: проверку пароля,
/// проверки состояния пользователя и ролей, создание и сохранение серверной сессии.
/// </summary>
public sealed class LoginCommandHandlerTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _sessionLifetime = TimeSpan.FromHours(12);
    private static readonly string _tokenHash = new string('a', Session.TokenHashLength);

    private const string Email = "admin@example.test";
    private const string RawToken = "raw-session-token";
    private const string Password = "correct-horse-battery";
    private const string Username = "admin";
    private const string FirstName = "Иван";
    private const string LastName = "Иванов";
    private const string Patronymic = "Иванович";
    private const string InvalidCredentialsMessage = "Учётная запись содержит некорректный набор ролей.";

    /// <summary>
    /// Проверяет, что верные учётные данные возвращают DTO входа и создают сессию с заданным сроком жизни.
    /// </summary>
    /// <param name="roleName">Имя единственной роли пользователя в репозитории.</param>
    /// <param name="expectedRole">Ожидаемая роль в результате входа.</param>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public async Task HandleAsync_ValidCredentials_ReturnsAuthenticatedAndPersistsSession(
        string roleName,
        UserRole expectedRole)
    {
        // Готовим активного пользователя и фейки, возвращающие успешный вход.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [roleName] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));
        using var cancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = cancellation.Token;

        // Email передан с пробелами по краям, чтобы проверить нормализацию команды.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand($"  {Email}  ", Password),
            cancellationToken);

        // Проверяем безопасный успешный вариант и данные снимка пользователя.
        LoginResult.Authenticated authenticated = Assert.IsType<LoginResult.Authenticated>(result.Value);
        UserDto dto = authenticated.User;
        Assert.Equal(user.Id, dto.Id);
        Assert.Equal(Email, dto.Email);
        Assert.Equal(Username, dto.Username);
        Assert.Equal(expectedRole, dto.Role);
        Assert.Equal(FirstName, dto.FirstName);
        Assert.Equal(LastName, dto.LastName);
        Assert.Equal(Patronymic, dto.Patronymic);
        Assert.Equal(RawToken, authenticated.SessionToken);
        Assert.Equal(_now.Add(_sessionLifetime), authenticated.ExpiresAtUtc);

        // Строковые представления не должны раскрывать сырой токен и персональные данные.
        string resultText = authenticated.ToString();
        Assert.DoesNotContain(RawToken, resultText);
        Assert.DoesNotContain(Email, resultText);
        Assert.DoesNotContain(Username, resultText);

        // Проверяем нормализацию email и передачу пароля, пользователя и токена отмены.
        Assert.Equal(1, users.FindByEmailCallCount);
        Assert.Equal(Email, users.RequestedEmail);
        Assert.Equal(cancellationToken, users.FindCancellationToken);
        Assert.Equal(1, passwords.CallCount);
        Assert.Same(user, passwords.RequestedUser);
        Assert.Equal(Password, passwords.RequestedPassword);
        Assert.Equal(cancellationToken, passwords.RequestedCancellationToken);
        Assert.Equal(1, users.GetRoleNamesCallCount);
        Assert.Equal(user.Id, users.RequestedRoleUserId);
        Assert.Equal(cancellationToken, users.RoleNamesCancellationToken);

        // Проверяем выпуск токена, его хеширование и созданную сессию из 12 часов.
        Assert.Equal(1, tokens.IssueCallCount);
        Assert.Equal(1, tokens.HashCallCount);
        Assert.Equal(RawToken, tokens.RequestedRawToken);
        Assert.Equal(1, sessions.AddCallCount);
        Session addedSession = Assert.IsType<Session>(sessions.AddedSession);
        Assert.NotEqual(Guid.Empty, addedSession.Id);
        Assert.Equal(user.Id, addedSession.UserId);
        Assert.Equal(_tokenHash, addedSession.TokenHash);
        Assert.Equal(_now, addedSession.CreatedAtUtc);
        Assert.Equal(_now.Add(_sessionLifetime), addedSession.ExpiresAtUtc);
        Assert.Null(addedSession.RevokedAtUtc);
        Assert.True(addedSession.IsActiveAt(_now));
        Assert.Equal(cancellationToken, sessions.AddCancellationToken);

        // Сессия должна быть сохранена ровно один раз через порт сохранения Identity.
        Assert.Equal(1, unitOfWork.SaveCallCount);
        Assert.Equal(cancellationToken, unitOfWork.RequestedCancellationToken);
    }

    /// <summary>
    /// Проверяет, что неизвестный email всё равно проходит проверку пароля и не раскрывается клиенту.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UnknownEmail_StillVerifiesPasswordAndReturnsInvalidCredentials()
    {
        // Репозиторий не находит пользователя, а проверка пароля должна выполниться с null.
        var users = new FakeUserRepository { FoundUser = null };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем попытку входа для неизвестного email.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Проверяем общий отказ и внутреннюю причину без email и пароля.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal("Пользователь с указанным email не найден.", failed.Message);
        Assert.DoesNotContain(Email, failed.Message);
        Assert.DoesNotContain(Password, failed.Message);
        Assert.Equal(1, users.FindByEmailCallCount);
        Assert.Equal(1, passwords.CallCount);
        Assert.Null(passwords.RequestedUser);
        Assert.Equal(Password, passwords.RequestedPassword);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что неверный пароль возвращает внутренний отказ без выпуска сессии.
    /// </summary>
    [Fact]
    public async Task HandleAsync_WrongPassword_ReturnsInvalidCredentialsWithoutIssuingSession()
    {
        // Пользователь найден, но проверка сохранённого хеша не проходит.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = false };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход с неверным паролем.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Проверяем ожидаемый отказ и отсутствие любых операций с сессией.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal("Неверный пароль.", failed.Message);
        Assert.Equal(1, passwords.CallCount);
        Assert.Same(user, passwords.RequestedUser);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, tokens.HashCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что деактивированный пользователь получает внутренний отказ без выпуска сессии.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InactiveUser_ReturnsInvalidCredentialsWithoutIssuingSession()
    {
        // Деактивируем пользователя после создания: пароль при этом остаётся верным.
        User user = CreateActiveUser();
        user.Deactivate();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход деактивированного пользователя.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Проверяем понятную внутреннюю причину и отсутствие сессии.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal("Учётная запись деактивирована.", failed.Message);
        Assert.Equal(1, passwords.CallCount);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что активный пользователь без назначенных ролей получает внутренний отказ.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NoRoles_ReturnsInvalidCredentialsWithRoleReason()
    {
        // Пустой набор ролей не позволяет сформировать безопасный снимок пользователя.
        await AssertInvalidRolesAsync([]);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с несколькими ролями получает внутренний отказ.
    /// </summary>
    [Fact]
    public async Task HandleAsync_MultipleRoles_ReturnsInvalidCredentialsWithRoleReason()
    {
        // В текущем срезе у пользователя должна быть ровно одна роль.
        await AssertInvalidRolesAsync([nameof(UserRole.Admin), nameof(UserRole.User)]);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с неизвестной ролью получает внутренний отказ.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UnknownRole_ReturnsInvalidCredentialsWithRoleReason()
    {
        // Имя роли вне перечисления UserRole означает повреждённые данные.
        await AssertInvalidRolesAsync(["SuperAdmin"]);
    }

    /// <summary>
    /// Проверяет, что повреждённый профиль без email не позволяет войти и не создаёт сессию.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UserWithoutEmail_ReturnsInvalidCredentialsWithProfileReason()
    {
        // Имитируем повреждённые данные, в которых отсутствует обязательный email.
        User user = CreateActiveUser();
        user.Email = "   ";
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход пользователя с повреждённым профилем.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Проверяем внутреннюю причину и отсутствие сессии, сохранения и утечки данных.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal("Учётная запись не содержит email.", failed.Message);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что повреждённый профиль без username не позволяет войти и не создаёт сессию.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UserWithoutUsername_ReturnsInvalidCredentialsWithProfileReason()
    {
        // Имитируем повреждённые данные, в которых отсутствует обязательный username.
        User user = CreateActiveUser();
        user.UserName = "   ";
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход пользователя с повреждённым username.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Проверяем внутреннюю причину и отсутствие сессии, сохранения и утечки данных.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal("Учётная запись не содержит username.", failed.Message);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что невалидный хеш токена от сервиса является технической ошибкой контракта.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InvalidTokenHash_ThrowsInvalidOperationWithoutAddingSession()
    {
        // Сервис токенов возвращает хеш неверного формата, что нарушает доменный контракт сессии.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = "invalid-token-hash" };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход и ожидаем стандартное исключение нарушения контракта.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new LoginCommand(Email, Password), CancellationToken.None));

        // Сообщение содержит код причины, но не сырой токен и не данные пользователя.
        Assert.Contains(IdentityErrorCodes.InvalidTokenHash, exception.Message);
        Assert.DoesNotContain(RawToken, exception.Message);
        Assert.DoesNotContain(Email, exception.Message);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что техническое исключение репозитория при поиске пользователя пробрасывается.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UserLookupThrows_PropagatesException()
    {
        // Задаём технический сбой чтения, который не является ожидаемым отказом входа.
        var expected = new InvalidOperationException("Сбой чтения пользователя.");
        var users = new FakeUserRepository { FindException = expected };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService();
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Ожидаем исходное исключение без маскировки бизнес-результатом.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new LoginCommand(Email, Password), CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что сбой сохранения сессии пробрасывается без подмены результатом.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SaveChangesThrows_PropagatesException()
    {
        // Сбой записи в БД — техническая ошибка, а не ожидаемый отказ входа.
        var expected = new InvalidOperationException("Сбой сохранения.");
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork { ExceptionToThrow = expected };
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Ожидаем исходное техническое исключение сохранения.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new LoginCommand(Email, Password), CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(1, sessions.AddCallCount);
        Assert.Equal(1, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что null вместо команды отклоняется до обращений к портам.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutCallingPorts()
    {
        // Готовим обработчик с валидными фейками, чтобы проверить только контракт аргумента.
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var tokens = new FakeSessionTokenService();
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // null-команда является ошибкой вызова, а не ожидаемым отказом.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));

        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый токен прерывает вход до обращений к портам.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeCallingPorts()
    {
        // Отменяем токен до вызова обработчика.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var tokens = new FakeSessionTokenService();
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Отмена должна иметь приоритет над обращением к портам.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new LoginCommand(Email, Password), cancellation.Token));

        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо репозитория пользователей.
    /// </summary>
    [Fact]
    public void Constructor_NullUserRepository_ThrowsArgumentNullException()
    {
        // Создаём обработчик без репозитория пользователей и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            null!,
            new FakePasswordVerifier(),
            new FakeSessionTokenService(),
            new FakeSessionRepository(),
            new FakeIdentityUnitOfWork(),
            new FakeTimeProvider(_now)));

        Assert.Equal("users", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо проверки пароля.
    /// </summary>
    [Fact]
    public void Constructor_NullPasswordVerifier_ThrowsArgumentNullException()
    {
        // Создаём обработчик без проверки пароля и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            null!,
            new FakeSessionTokenService(),
            new FakeSessionRepository(),
            new FakeIdentityUnitOfWork(),
            new FakeTimeProvider(_now)));

        Assert.Equal("passwords", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо сервиса токенов.
    /// </summary>
    [Fact]
    public void Constructor_NullTokenService_ThrowsArgumentNullException()
    {
        // Создаём обработчик без сервиса токенов и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            new FakePasswordVerifier(),
            null!,
            new FakeSessionRepository(),
            new FakeIdentityUnitOfWork(),
            new FakeTimeProvider(_now)));

        Assert.Equal("tokens", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо репозитория сессий.
    /// </summary>
    [Fact]
    public void Constructor_NullSessionRepository_ThrowsArgumentNullException()
    {
        // Создаём обработчик без репозитория сессий и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            new FakePasswordVerifier(),
            new FakeSessionTokenService(),
            null!,
            new FakeIdentityUnitOfWork(),
            new FakeTimeProvider(_now)));

        Assert.Equal("sessions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо порта сохранения.
    /// </summary>
    [Fact]
    public void Constructor_NullUnitOfWork_ThrowsArgumentNullException()
    {
        // Создаём обработчик без порта сохранения и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            new FakePasswordVerifier(),
            new FakeSessionTokenService(),
            new FakeSessionRepository(),
            null!,
            new FakeTimeProvider(_now)));

        Assert.Equal("unitOfWork", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо источника времени.
    /// </summary>
    [Fact]
    public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
    {
        // Создаём обработчик без источника времени и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            new FakePasswordVerifier(),
            new FakeSessionTokenService(),
            new FakeSessionRepository(),
            new FakeIdentityUnitOfWork(),
            null!));

        Assert.Equal("timeProvider", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что некорректный набор ролей возвращает внутренний отказ без создания сессии.
    /// </summary>
    /// <param name="roleNames">Имена ролей, возвращённые репозиторием.</param>
    /// <returns>Задача проверки отказа.</returns>
    private static async Task AssertInvalidRolesAsync(string[] roleNames)
    {
        // Пользователь активен и пароль верен; повреждён только набор ролей.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = roleNames };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var tokens = new FakeSessionTokenService { RawToken = RawToken, HashResult = _tokenHash };
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        var handler = new LoginCommandHandler(
            users,
            passwords,
            tokens,
            sessions,
            unitOfWork,
            new FakeTimeProvider(_now));

        // Выполняем вход пользователя с повреждённым набором ролей.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(Email, Password),
            CancellationToken.None);

        // Ожидаем внутренний отказ и отсутствие выпуска или сохранения сессии.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal(InvalidCredentialsMessage, failed.Message);
        Assert.Equal(1, users.GetRoleNamesCallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
    }

    /// <summary>
    /// Создаёт активного пользователя с валидным профилем для тестов входа.
    /// </summary>
    /// <returns>Активная учётная запись с фиксированными данными.</returns>
    private static User CreateActiveUser()
    {
        // Доменная фабрика проверяет профиль и создаёт активную учётную запись.
        Result<User, OperationError> result = User.Create(
            Email,
            Username,
            FirstName,
            LastName,
            Patronymic,
            _now);

        // В тестах используются только корректные данные, поэтому ожидаем успешный вариант.
        return Assert.IsType<User>(result.Value);
    }
}

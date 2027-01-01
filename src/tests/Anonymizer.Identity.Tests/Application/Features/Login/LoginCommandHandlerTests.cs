using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Login;

/// <summary>
/// Проверяет бизнес-сценарий входа на уровне Application: проверку пароля, состояния пользователя,
/// ролей и профиля, а также делегирование выпуска сессии порту <see cref="ISessionIssuer"/>.
/// </summary>
/// <remarks>
/// Генерация токена, создание и сохранение сессии проверяются на уровне <c>SessionIssuer</c><br/>
/// интеграционными тестами с PostgreSQL; здесь порт заменён <see cref="FakeSessionIssuer"/>.
/// </remarks>
public sealed class LoginCommandHandlerTests
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        26,
        12,
        0,
        0,
        TimeSpan.Zero);
    private const string Email = "admin@example.test";
    private const string RawToken = "raw-session-token";
    private const string Password = "correct-horse-battery";
    private const string Username = "admin";
    private const string FirstName = "Иван";
    private const string LastName = "Иванов";
    private const string Patronymic = "Иванович";
    private const string InvalidCredentialsMessage = "Учётная запись содержит некорректный набор ролей.";
    private const string CredentialsChangedMessage = "Учётные данные изменились во время входа.";

    /// <summary>
    /// Проверяет, что верные учётные данные возвращают DTO и данные сессии, выпущенной портом.
    /// </summary>
    /// <param name="roleName">Имя единственной роли пользователя в репозитории.</param>
    /// <param name="expectedRole">Ожидаемая роль в результате входа.</param>
    /// <returns>Задача проверки успешного входа.</returns>
    [Theory]
    [InlineData(nameof(UserRole.Admin), UserRole.Admin)]
    [InlineData(nameof(UserRole.User), UserRole.User)]
    public async Task HandleAsync_ValidCredentials_ReturnsAuthenticatedAndDelegatesSessionIssue(
        string roleName,
        UserRole expectedRole)
    {
        // Готовим активного пользователя и фейки, возвращающие успешный вход и выпуск сессии.
        User user = CreateActiveUser();
        user.EmailConfirmed = expectedRole == UserRole.User;
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [roleName] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer
        {
            Result = new SessionIssueResult.Issued(
                RawToken,
                _now.AddHours(12))
        };
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);
        using var cancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = cancellation.Token;

        // Email передан с пробелами по краям, чтобы проверить нормализацию команды.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                $"  {Email}  ",
                Password),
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
        Assert.Equal(_now.AddHours(12), authenticated.ExpiresAtUtc);

        // Строковые представления не должны раскрывать сырой токен и персональные данные.
        string resultText = authenticated.ToString();

        Assert.DoesNotContain(RawToken, resultText);
        Assert.DoesNotContain(Email, resultText);
        Assert.DoesNotContain(Username, resultText);

        // Проверяем нормализацию email и передачу пользователя, пароля и токена отмены во все порты.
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

        // Порт получает именно проверенный снимок владельца, а обработчик не обращается к БД напрямую.
        Assert.Equal(1, sessions.CallCount);
        Assert.Same(user, sessions.RequestedUser);
        Assert.Equal(cancellationToken, sessions.RequestedCancellationToken);
    }

    /// <summary>
    /// Обычный пользователь без подтверждённого адреса не получает сессию даже с верным паролем.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UnconfirmedUser_DoesNotIssueSession()
    {
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.User)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer
        {
            Result = new SessionIssueResult.Issued(
                RawToken,
                _now.AddHours(12))
        };
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            CancellationToken.None);

        Assert.IsType<LoginResult.InvalidCredentials>(result.Value);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что неизвестный email всё равно проходит проверку пароля и не раскрывается клиенту.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_UnknownEmail_StillVerifiesPasswordAndDoesNotIssueSession()
    {
        // Репозиторий не находит пользователя, а проверка пароля должна выполниться с null.
        var users = new FakeUserRepository { FoundUser = null };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Выполняем попытку входа для неизвестного email.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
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
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что неверный пароль возвращает внутренний отказ без обращения к выпуску сессии.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_WrongPassword_ReturnsInvalidCredentialsWithoutIssuingSession()
    {
        // Пользователь найден, но проверка сохранённого хеша не проходит.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = false };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Выполняем вход с неверным паролем.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            CancellationToken.None);

        // Проверяем ожидаемый отказ и отсутствие любых операций с сессией.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal("Неверный пароль.", failed.Message);
        Assert.Equal(1, passwords.CallCount);
        Assert.Same(user, passwords.RequestedUser);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что деактивированный пользователь получает внутренний отказ без выпуска сессии.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_InactiveUser_ReturnsInvalidCredentialsWithoutIssuingSession()
    {
        // Деактивируем пользователя после создания: пароль при этом остаётся верным.
        User user = CreateActiveUser();
        user.Deactivate();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Выполняем вход деактивированного пользователя.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            CancellationToken.None);

        // Проверяем понятную внутреннюю причину и отсутствие сессии.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal("Учётная запись деактивирована.", failed.Message);
        Assert.Equal(1, passwords.CallCount);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что активный пользователь без назначенных ролей получает внутренний отказ.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_NoRoles_ReturnsInvalidCredentialsWithRoleReason()
    {
        // Пустой набор ролей не позволяет сформировать безопасный снимок пользователя.
        await AssertInvalidRolesAsync([]);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с несколькими ролями получает внутренний отказ.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_MultipleRoles_ReturnsInvalidCredentialsWithRoleReason()
    {
        // В текущем срезе у пользователя должна быть ровно одна роль.
        await AssertInvalidRolesAsync([nameof(UserRole.Admin), nameof(UserRole.User)]);
    }

    /// <summary>
    /// Проверяет, что активный пользователь с неизвестной ролью получает внутренний отказ.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_UnknownRole_ReturnsInvalidCredentialsWithRoleReason()
    {
        // Имя роли вне перечисления UserRole означает повреждённые данные.
        await AssertInvalidRolesAsync(["SuperAdmin"]);
    }

    /// <summary>
    /// Проверяет, что повреждённый профиль без email не позволяет войти и не выпускает сессию.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_UserWithoutEmail_ReturnsInvalidCredentialsWithProfileReason()
    {
        // Имитируем повреждённые данные, в которых отсутствует обязательный email.
        await AssertInvalidProfileAsync(
            user => user.Email = "   ",
            "Учётная запись не содержит email.");
    }

    /// <summary>
    /// Проверяет, что повреждённый профиль без username не позволяет войти и не выпускает сессию.
    /// </summary>
    /// <returns>Задача проверки отказа.</returns>
    [Fact]
    public async Task HandleAsync_UserWithoutUsername_ReturnsInvalidCredentialsWithProfileReason()
    {
        // Имитируем повреждённые данные, в которых отсутствует обязательный username.
        await AssertInvalidProfileAsync(
            user => user.UserName = "   ",
            "Учётная запись не содержит username.");
    }

    /// <summary>
    /// Проверяет, что конкурентное изменение учётных данных преобразуется в безопасный общий отказ.
    /// </summary>
    /// <returns>Задача проверки преобразования результата порта.</returns>
    [Fact]
    public async Task HandleAsync_CredentialsChanged_ReturnsInvalidCredentialsWithSafeReason()
    {
        // Порт сообщает, что владелец изменился до сохранения сессии; токен при этом не выдаётся.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer { Result = new SessionIssueResult.CredentialsChanged() };
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);
        using var cancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = cancellation.Token;

        // Выполняем вход, во время которого учётные данные уже изменились.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            cancellationToken);

        // Наружу возвращается общий отказ; внутренняя причина безопасна и не содержит персональных данных.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal(CredentialsChangedMessage, failed.Message);
        Assert.DoesNotContain(Email, failed.Message);
        Assert.DoesNotContain(Password, failed.Message);
        Assert.Equal(1, sessions.CallCount);
        Assert.Same(user, sessions.RequestedUser);
        Assert.Equal(cancellationToken, sessions.RequestedCancellationToken);
    }

    /// <summary>
    /// Проверяет, что техническое исключение репозитория при поиске пользователя пробрасывается.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_UserLookupThrows_PropagatesException()
    {
        // Задаём технический сбой чтения, который не является ожидаемым отказом входа.
        var expected = new InvalidOperationException("Сбой чтения пользователя.");
        var users = new FakeUserRepository { FindException = expected };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Ожидаем исходное исключение без маскировки бизнес-результатом.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                new LoginCommand(
                    Email,
                    Password),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что техническое исключение проверки пароля пробрасывается без выпуска сессии.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_PasswordVerificationThrows_PropagatesException()
    {
        // Сбой хешера или инфраструктуры не должен превращаться в бизнес-отказ или выдавать сессию.
        var expected = new InvalidOperationException("Сбой проверки пароля.");
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true, ExceptionToThrow = expected };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Ожидаем исходное исключение и отсутствие обращения к выпуску сессии.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                new LoginCommand(
                    Email,
                    Password),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(0, users.GetRoleNamesCallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что техническое исключение чтения ролей пробрасывается без выпуска сессии.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_RoleLookupThrows_PropagatesException()
    {
        // Сбой чтения ролей является технической ошибкой, а не повреждением профиля.
        var expected = new InvalidOperationException("Сбой чтения ролей.");
        User user = CreateActiveUser();
        var users = new FakeUserRepository
        {
            FoundUser = user,
            RoleNamesException = expected
        };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Ожидаем исходное исключение и отсутствие обращения к выпуску сессии.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                new LoginCommand(
                    Email,
                    Password),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что технический сбой выпуска сессии пробрасывается без преобразования в отказ.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_SessionIssueThrows_PropagatesException()
    {
        // Сбой транзакции или сохранения сессии — техническая ошибка, а не ожидаемый отказ входа.
        var expected = new InvalidOperationException("Сбой сохранения.");
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer { ExceptionToThrow = expected };
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Ожидаем исходное техническое исключение выпуска сессии.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                new LoginCommand(
                    Email,
                    Password),
                CancellationToken.None));

        Assert.Same(expected, actual);
        Assert.Equal(1, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что null вместо команды отклоняется до обращений к портам.
    /// </summary>
    /// <returns>Задача проверки контракта аргумента.</returns>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutCallingPorts()
    {
        // Готовим обработчик с валидными фейками, чтобы проверить только контракт аргумента.
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // null-команда является ошибкой вызова, а не ожидаемым отказом.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(
                null!,
                CancellationToken.None));

        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый токен прерывает вход до обращений к портам.
    /// </summary>
    /// <returns>Задача проверки приоритета отмены.</returns>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeCallingPorts()
    {
        // Отменяем токен до вызова обработчика.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Отмена должна иметь приоритет над обращением к портам.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(
                new LoginCommand(
                    Email,
                    Password),
                cancellation.Token));

        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, sessions.CallCount);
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
            new FakeSessionIssuer()));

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
            new FakeSessionIssuer()));

        Assert.Equal("passwords", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет null вместо порта выпуска сессии.
    /// </summary>
    [Fact]
    public void Constructor_NullSessionIssuer_ThrowsArgumentNullException()
    {
        // Создаём обработчик без выпуска сессии и проверяем имя параметра.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new LoginCommandHandler(
            new FakeUserRepository(),
            new FakePasswordVerifier(),
            null!));

        Assert.Equal("sessions", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что некорректный набор ролей возвращает внутренний отказ без выпуска сессии.
    /// </summary>
    /// <param name="roleNames">Имена ролей, возвращённые репозиторием.</param>
    /// <returns>Задача проверки отказа.</returns>
    private static async Task AssertInvalidRolesAsync(string[] roleNames)
    {
        // Пользователь активен и пароль верен; повреждён только набор ролей.
        User user = CreateActiveUser();
        var users = new FakeUserRepository { FoundUser = user, RoleNames = roleNames };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Выполняем вход пользователя с повреждённым набором ролей.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            CancellationToken.None);

        // Ожидаем внутренний отказ и отсутствие выпуска сессии.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal(InvalidCredentialsMessage, failed.Message);
        Assert.Equal(1, users.GetRoleNamesCallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет отказ для пользователя с повреждённым полем профиля.
    /// </summary>
    /// <param name="corrupt">Действие, повреждающее обязательное поле профиля.</param>
    /// <param name="expectedReason">Ожидаемая внутренняя причина отказа.</param>
    /// <returns>Задача проверки отказа.</returns>
    private static async Task AssertInvalidProfileAsync(
        Action<User> corrupt,
        string expectedReason)
    {
        // Пользователь и остальные данные валидны; повреждаем только проверяемое поле.
        User user = CreateActiveUser();
        corrupt(user);
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer();
        LoginCommandHandler handler = new(
            users,
            passwords,
            sessions);

        // Выполняем вход пользователя с повреждённым профилем.
        LoginResult result = await handler.HandleAsync(
            new LoginCommand(
                Email,
                Password),
            CancellationToken.None);

        // Проверяем внутреннюю причину и отсутствие выпуска сессии и утечки данных.
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal(expectedReason, failed.Message);
        Assert.Equal(1, users.GetRoleNamesCallCount);
        Assert.Equal(0, sessions.CallCount);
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

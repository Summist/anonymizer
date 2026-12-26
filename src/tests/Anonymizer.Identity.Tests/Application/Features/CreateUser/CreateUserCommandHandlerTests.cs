using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.CreateUser;

/// <summary>
/// Проверяет бизнес-сценарий создания учётной записи администратором на уровне Application.
/// </summary>
/// <remarks>
/// Транзакция, проверка прав по базе, дублей и назначение роли принадлежат инфраструктуре<br/>
/// и проверяются интеграционными тестами. Здесь <see cref="IUserRegistrationService"/> и <see cref="ICurrentUser"/><br/>
/// заменены фейками, чтобы проверить только протокол обработчика.
/// </remarks>
public sealed class CreateUserCommandHandlerTests
{
    /// <summary>
    /// Фиксированный момент создания учётной записи в UTC.
    /// </summary>
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 26, 12, 30, 0, TimeSpan.Zero);

    /// <summary>
    /// Нормализованный email, который должен получить порт регистрации.
    /// </summary>
    private const string Email = "Member@Example.Test";

    /// <summary>
    /// Нормализованный username, который должен получить порт регистрации.
    /// </summary>
    private const string Username = "member.one";

    /// <summary>
    /// Исходный пароль с пробелами по краям: пробелы значимы и не должны обрезаться.
    /// </summary>
    private const string Password = "  creation test  ";

    /// <summary>
    /// Нормализованное имя пользователя.
    /// </summary>
    private const string FirstName = "Анна Мария";

    /// <summary>
    /// Нормализованная фамилия пользователя.
    /// </summary>
    private const string LastName = "Тестова";

    /// <summary>
    /// Нормализованное отчество пользователя.
    /// </summary>
    private const string Patronymic = "Ивановна";

    /// <summary>
    /// Проверяет успешное создание для ролей User и Admin: порт получает администратора, нормализованный аккаунт,
    /// запрошенную роль, момент создания и токен, а DTO содержит запрошенную роль.
    /// </summary>
    /// <param name="role">Запрошенная роль новой учётной записи.</param>
    /// <returns>Задача проверки результата и аргументов порта.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task HandleAsync_ActiveAdministrator_ReturnsUserDtoWithRequestedRoleAndPassesArguments(UserRole role)
    {
        // Готовим фейк, который вернёт заранее созданную доменную учётную запись.
        var administratorId = Guid.NewGuid();
        var registration = new FakeUserRegistrationService();
        User created = CreateUser();
        AdministrativeUserCreationResult outcome = created;
        registration.AdministrativeCreationOutcome = outcome;
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(administratorId));
        CreateUserCommand command = CreateValidCommand(role);
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу в порт.
        CreateUserResult result = await handler.HandleAsync(command, cancellation.Token);

        // Проверяем успешный исход и поля снимка с запрошенной ролью.
        UserDto dto = Assert.IsType<UserDto>(result.Value);
        Assert.Equal(created.Id, dto.Id);
        Assert.Equal(Email, dto.Email);
        Assert.Equal(Username, dto.Username);
        Assert.Equal(role, dto.Role);
        Assert.Equal(FirstName, dto.FirstName);
        Assert.Equal(LastName, dto.LastName);
        Assert.Equal(Patronymic, dto.Patronymic);

        // Административное создание не должно обращаться к самостоятельной регистрации порта.
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);

        // Проверяем идентификатор вызывающего, роль, нормализацию аккаунта, исходный пароль, момент создания и токен.
        Assert.Equal(administratorId, registration.RequestedAdministratorId);
        Assert.Equal(role, registration.RequestedCreateRole);
        UserAccountInput account = Assert.IsAssignableFrom<UserAccountInput>(registration.RequestedCreateAccount);
        Assert.Equal(Email, account.Email);
        Assert.Equal(Username, account.Username);
        Assert.Equal(Password, account.Password);
        Assert.Equal(FirstName, account.FirstName);
        Assert.Equal(LastName, account.LastName);
        Assert.Equal(Patronymic, account.Patronymic);
        Assert.Equal(_createdAtUtc, registration.RequestedCreateCreatedAtUtc);
        Assert.Equal(cancellation.Token, registration.RequestedCreateCancellationToken);
    }

    /// <summary>
    /// Проверяет, что при отсутствующем UserId даже с заданным SessionId возвращается Unauthenticated без вызова порта.
    /// </summary>
    /// <returns>Задача проверки отказа неаутентифицированного вызова.</returns>
    [Fact]
    public async Task HandleAsync_NullUserIdWithSessionId_ReturnsUnauthenticatedWithoutCallingService()
    {
        // SessionId задан намеренно: он не заменяет отсутствующий идентификатор пользователя.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(null));

        // Выполняем команду от имени неаутентифицированного вызывающего.
        CreateUserResult result = await handler.HandleAsync(CreateValidCommand(UserRole.User), CancellationToken.None);

        // Ожидаем Unauthenticated и полное отсутствие вызовов порта.
        Assert.IsType<CreateUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что при пустом Guid вызывающего даже с заданным SessionId возвращается Unauthenticated без вызова порта.
    /// </summary>
    /// <returns>Задача проверки отказа неаутентифицированного вызова.</returns>
    [Fact]
    public async Task HandleAsync_EmptyUserIdWithSessionId_ReturnsUnauthenticatedWithoutCallingService()
    {
        // Пустой Guid — отсутствие личности; SessionId не должен влиять на решение.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(Guid.Empty));

        // Выполняем команду от имени вызывающего с пустым идентификатором.
        CreateUserResult result = await handler.HandleAsync(CreateValidCommand(UserRole.User), CancellationToken.None);

        // Ожидаем Unauthenticated и отсутствие обращений к порту.
        Assert.IsType<CreateUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что отказ сервиса Forbidden мапится во вложенный вариант результата команды Forbidden.
    /// </summary>
    /// <returns>Задача проверки маппинга запрета.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsForbidden_ReturnsForbidden()
    {
        // Сервис сообщает, что вызывающий не является активным администратором.
        var administratorId = Guid.NewGuid();
        AdministrativeUserCreationResult outcome = new AdministrativeUserCreationResult.Forbidden();
        var registration = new FakeUserRegistrationService { AdministrativeCreationOutcome = outcome };
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(administratorId));

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        CreateUserResult result = await handler.HandleAsync(CreateValidCommand(UserRole.User), CancellationToken.None);

        // Запрет возвращается без исключения и без подмены другим исходом.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(administratorId, registration.RequestedAdministratorId);
    }

    /// <summary>
    /// Проверяет, что конфликт уникальности, возвращённый сервисом, мапится в RegistrationConflict.
    /// </summary>
    /// <returns>Задача проверки маппинга конфликта.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsConflict_ReturnsRegistrationConflict()
    {
        // Сервис сообщает, что email или username уже заняты.
        var administratorId = Guid.NewGuid();
        AdministrativeUserCreationResult outcome = new RegistrationConflict();
        var registration = new FakeUserRegistrationService { AdministrativeCreationOutcome = outcome };
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(administratorId));

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        CreateUserResult result = await handler.HandleAsync(CreateValidCommand(UserRole.User), CancellationToken.None);

        // Конфликт возвращается общим типом RegistrationConflict и фиксируется один вызов порта.
        Assert.IsType<RegistrationConflict>(result.Value);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что недоступность роли, возвращённая сервисом, мапится в RegistrationRoleUnavailable.
    /// </summary>
    /// <returns>Задача проверки маппинга недоступности роли.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsRoleUnavailable_ReturnsRegistrationRoleUnavailable()
    {
        // Сервис сообщает, что запрошенная роль отсутствует или повреждена.
        var administratorId = Guid.NewGuid();
        AdministrativeUserCreationResult outcome = new RegistrationRoleUnavailable();
        var registration = new FakeUserRegistrationService { AdministrativeCreationOutcome = outcome };
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(administratorId));

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        CreateUserResult result = await handler.HandleAsync(CreateValidCommand(UserRole.Admin), CancellationToken.None);

        // Недоступность роли возвращается без подмены запретом или успехом.
        Assert.IsType<RegistrationRoleUnavailable>(result.Value);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый вызов не доходит до порта регистрации.
    /// </summary>
    /// <returns>Задача проверки предотмены.</returns>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeCallingService()
    {
        // Настраиваем успешный исход, чтобы при ошибочном вызове порта тест получил успех, а не сбой фейка.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(Guid.NewGuid()));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Ожидаем отмену до обращения к сервису регистрации.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(CreateValidCommand(UserRole.User), cancellation.Token));

        // Побочных вызовов порта быть не должно.
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что техническое исключение сервиса пробрасывается без подмены бизнес-результатом.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_ServiceThrows_PropagatesException()
    {
        // Имитируем сбой внутри инфраструктуры при административном создании.
        var expected = new InvalidOperationException("Сбой административного создания.");
        var registration = new FakeUserRegistrationService { AdministrativeCreationException = expected };
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(Guid.NewGuid()));

        // Исключение должно дойти до вызывающего кода без преобразования в бизнес-отказ.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(CreateValidCommand(UserRole.User), CancellationToken.None));

        // Сверяем исходное исключение и факт одного вызова порта.
        Assert.Same(expected, actual);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующую команду до обращения к порту.
    /// </summary>
    /// <returns>Задача проверки контракта аргумента.</returns>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutCallingService()
    {
        // Создаём исправный обработчик с аутентифицированным вызывающим и передаём null вместо команды.
        var registration = new FakeUserRegistrationService();
        CreateUserCommandHandler handler = CreateHandler(registration, CreateCaller(Guid.NewGuid()));

        // Ожидаем ошибку контракта вызова до любого обращения к сервису.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));

        // Проверяем имя параметра и отсутствие вызовов порта.
        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий сервис регистрации.
    /// </summary>
    [Fact]
    public void Constructor_NullRegistrationService_ThrowsArgumentNullException()
    {
        // Передаём null вместо IUserRegistrationService.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new CreateUserCommandHandler(
            null!,
            CreateCaller(Guid.NewGuid()),
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("registrationService", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий источник текущего пользователя.
    /// </summary>
    [Fact]
    public void Constructor_NullCurrentUser_ThrowsArgumentNullException()
    {
        // Передаём null вместо ICurrentUser.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new CreateUserCommandHandler(
            new FakeUserRegistrationService(),
            null!,
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("currentUser", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий источник времени.
    /// </summary>
    [Fact]
    public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
    {
        // Передаём null вместо TimeProvider.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new CreateUserCommandHandler(
            new FakeUserRegistrationService(),
            CreateCaller(Guid.NewGuid()),
            null!));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("timeProvider", exception.ParamName);
    }

    /// <summary>
    /// Создаёт корректную доменную учётную запись с фиксированными нормализованными полями.
    /// </summary>
    /// <returns>Активная учётная запись для успешного исхода фейкового сервиса.</returns>
    private static User CreateUser()
    {
        // Доменная фабрика проверяет профиль и создаёт активную учётную запись.
        Result<User, OperationError> result = User.Create(
            Email,
            Username,
            FirstName,
            LastName,
            Patronymic,
            _createdAtUtc);

        // Для теста нужен успешный вариант фабрики с сущностью User.
        return Assert.IsType<User>(result.Value);
    }

    /// <summary>
    /// Создаёт команду административного создания с пробелами, которые должны нормализоваться.
    /// </summary>
    /// <param name="role">Запрошенная роль новой учётной записи.</param>
    /// <returns>Команда с валидным, но не нормализованным профилем.</returns>
    private static CreateUserCommand CreateValidCommand(UserRole role)
    {
        // Email, username и ФИО передаём с пробелами по краям и внутри ФИО; пароль остаётся исходным.
        return new CreateUserCommand(
            "  Member@Example.Test  ",
            "  member.one  ",
            Password,
            "  Анна   Мария  ",
            "  Тестова  ",
            role,
            "  Ивановна  ");
    }

    /// <summary>
    /// Создаёт фейкового текущего пользователя с заданным идентификатором и непустой сессией.
    /// </summary>
    /// <param name="userId">Идентификатор вызывающего пользователя или <see langword="null"/>.</param>
    /// <returns>Фейк <see cref="ICurrentUser"/> для проверки обработчика.</returns>
    /// <remarks>
    /// SessionId всегда задан, чтобы тесты убедились: он не заменяет UserId и не влияет на аутентификацию.
    /// </remarks>
    private static FakeCurrentUser CreateCaller(Guid? userId)
    {
        // Заполняем только доступные обработчику сведения о текущем запросе.
        return new FakeCurrentUser
        {
            UserId = userId,
            SessionId = Guid.NewGuid()
        };
    }

    /// <summary>
    /// Создаёт бизнес-обработчик с фейковыми зависимостями и фиксированным временем.
    /// </summary>
    /// <param name="registration">Фейковый сервис регистрации.</param>
    /// <param name="currentUser">Фейковый текущий пользователь.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync без валидации входа.</returns>
    private static CreateUserCommandHandler CreateHandler(
        FakeUserRegistrationService registration,
        FakeCurrentUser currentUser)
    {
        // Время фиксируем, чтобы проверять передачу createdAtUtc без зависимости от системных часов.
        var timeProvider = new FakeTimeProvider(_createdAtUtc);

        return new CreateUserCommandHandler(registration, currentUser, timeProvider);
    }
}

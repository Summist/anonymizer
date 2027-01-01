using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Authorization;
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
/// и проверяются интеграционными тестами. Здесь <see cref="IUserRegistrationService"/>, <see cref="ICurrentUser"/><br/>
/// и <see cref="Anonymizer.BuildingBlocks.Authorization.IPermissionChecker"/> заменены фейками, чтобы проверить<br/>
/// протокол обработчика, включая дополнительное разрешение <c>Users.CreateAdmin</c> для роли администратора.<br/>
/// Вызывающий моделируется явно: администратор имеет роль <see cref="UserRole.Admin"/> и<br/>
/// <see cref="FakeCurrentUser.IsAuthenticated"/> истинно, анонимный — нет.
/// </remarks>
public sealed class CreateUserCommandHandlerTests
{
    /// <summary>
    /// Фиксированный момент создания учётной записи в UTC.
    /// </summary>
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        26,
        12,
        30,
        0,
        TimeSpan.Zero);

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
        FakePermissionChecker permissionChecker = CreateAdministratorPermissionChecker();
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(administratorId),
            permissionChecker);
        CreateUserCommand command = CreateValidCommand(role);
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу в порт.
        CreateUserResult result = await handler.HandleAsync(
            command,
            cancellation.Token);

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

        // Обработчик проверяет только CreateAdmin и только для роли Admin; Users.Create остаётся декоратору.
        if (role == UserRole.Admin)
        {
            Assert.Equal(1, permissionChecker.HasPermissionCallCount);
            Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
        }
        else
        {
            Assert.Equal(0, permissionChecker.HasPermissionCallCount);
            Assert.Null(permissionChecker.RequestedPermission);
        }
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
        FakePermissionChecker permissionChecker = CreateAdministratorPermissionChecker();
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(null),
            permissionChecker);

        // Выполняем команду от имени неаутентифицированного вызывающего.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.User),
            CancellationToken.None);

        // Ожидаем Unauthenticated и полное отсутствие вызовов порта и проверки разрешений.
        Assert.IsType<CreateUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, permissionChecker.HasPermissionCallCount);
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
        FakePermissionChecker permissionChecker = CreateAdministratorPermissionChecker();
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.Empty),
            permissionChecker);

        // Выполняем команду от имени вызывающего с пустым идентификатором.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Ожидаем Unauthenticated и отсутствие обращений к порту и проверке разрешений.
        Assert.IsType<CreateUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, permissionChecker.HasPermissionCallCount);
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
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(administratorId),
            CreateAdministratorPermissionChecker());

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.User),
            CancellationToken.None);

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
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(administratorId),
            CreateAdministratorPermissionChecker());

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.User),
            CancellationToken.None);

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
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(administratorId),
            CreateAdministratorPermissionChecker());

        // Выполняем команду с ролью Admin: дополнительное разрешение у фейка есть, поэтому вызов доходит до порта.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Недоступность роли возвращается без подмены запретом или успехом.
        Assert.IsType<RegistrationRoleUnavailable>(result.Value);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый вызов не доходит до порта регистрации и проверки разрешений.
    /// </summary>
    /// <returns>Задача проверки предотмены.</returns>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeCallingService()
    {
        // Настраиваем успешный исход, чтобы при ошибочном вызове порта тест получил успех, а не сбой фейка.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = CreateAdministratorPermissionChecker();
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Ожидаем отмену до обращения к сервису регистрации и проверке прав.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(
                CreateValidCommand(UserRole.Admin),
                cancellation.Token));

        // Побочных вызовов порта и проверки разрешений быть не должно.
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, permissionChecker.HasPermissionCallCount);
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
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            CreateAdministratorPermissionChecker());

        // Исключение должно дойти до вызывающего кода без преобразования в бизнес-отказ.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                CreateValidCommand(UserRole.User),
                CancellationToken.None));

        // Сверяем исходное исключение и факт одного вызова порта.
        Assert.Same(expected, actual);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что при наличии только Users.Create обычный пользователь создаётся без проверки CreateAdmin.
    /// </summary>
    /// <returns>Задача проверки успешного создания роли User.</returns>
    [Fact]
    public async Task HandleAsync_CheckerWithCreateOnly_UserRole_CallsServiceOnceAndReturnsUserDto()
    {
        // Аутентифицированный вызывающий имеет только общее разрешение Users.Create.
        var registration = new FakeUserRegistrationService();
        User created = CreateUser();
        AdministrativeUserCreationResult outcome = created;
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.Create);
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Для роли User дополнительное разрешение CreateAdmin не требуется.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.User),
            CancellationToken.None);

        // Порт вызывается ровно один раз, обработчик возвращает снимок, а checker не запрашивается.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(UserRole.User, dto.Role);
        Assert.Equal(created.Id, dto.Id);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, permissionChecker.HasPermissionCallCount);
    }

    /// <summary>
    /// Проверяет, что без Users.CreateAdmin запрос роли Admin отклоняется бизнес-отказом Forbidden до порта.
    /// </summary>
    /// <returns>Задача проверки разграничения прав на создание администратора.</returns>
    [Fact]
    public async Task HandleAsync_CheckerWithCreateOnly_AdminRole_ReturnsForbiddenWithoutCallingService()
    {
        // Настраиваем успешный исход порта, чтобы убедиться: при запрете он не должен вызываться.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.Create);
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Роль Admin требует дополнительного разрешения, которого у checker нет.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Возвращается бизнес-отказ Forbidden без обращения к порту; запрошен только CreateAdmin, не Users.Create.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что с разрешением CreateAdmin (без общего Users.Create) прямой вызов обработчика для роли Admin доходит до порта.
    /// </summary>
    /// <returns>Задача проверки успешного создания администратора.</returns>
    [Fact]
    public async Task HandleAsync_CheckerWithCreateAdminOnly_AdminRole_CallsServiceAndReturnsUserDto()
    {
        // Обработчик отвечает только за дополнительное разрешение; общее Users.Create проверяет декоратор.
        var registration = new FakeUserRegistrationService();
        User created = CreateUser();
        AdministrativeUserCreationResult outcome = created;
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.CreateAdmin);
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Дополнительное разрешение выдано, поэтому порт вызывается один раз.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Возвращается снимок созданного администратора, а checker запросил ровно CreateAdmin.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.Equal(created.Id, dto.Id);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что с обоими разрешениями Users.Create и Users.CreateAdmin роль Admin создаётся через порт.
    /// </summary>
    /// <returns>Задача проверки успешного создания администратора с полным набором прав.</returns>
    [Fact]
    public async Task HandleAsync_CheckerWithCreateAndCreateAdmin_AdminRole_CallsServiceAndReturnsUserDto()
    {
        // Администратор с полным набором нужных для сценария разрешений.
        var registration = new FakeUserRegistrationService();
        User created = CreateUser();
        AdministrativeUserCreationResult outcome = created;
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(
                IdentityPermissions.Users.Create,
                IdentityPermissions.Users.CreateAdmin);
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Запрос роли Admin проходит проверку дополнительного разрешения и доходит до порта.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Порт вызывается один раз с ролью Admin, DTO содержит запрошенную роль.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.Equal(created.Id, dto.Id);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(UserRole.Admin, registration.RequestedCreateRole);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что анонимный checker отклоняет создание администратора даже при выданном CreateAdmin.
    /// </summary>
    /// <returns>Задача проверки отказа при неаутентифицированном checker.</returns>
    [Fact]
    public async Task HandleAsync_AnonymousCheckerWithCreateAdminGranted_AdminRole_ReturnsForbiddenWithoutCallingService()
    {
        // IsAuthenticated=false означает анонимный контекст: выданное имя разрешения не должно действовать.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = false }
            .Grant(IdentityPermissions.Users.CreateAdmin);
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Анонимный checker возвращает false, поэтому обработчик отказывает без вызова порта.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Forbidden, ноль вызовов порта; checker был спрошен ровно про CreateAdmin.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что аутентифицированный checker с пустым набором разрешений отклоняет создание администратора.
    /// </summary>
    /// <returns>Задача проверки отказа при отсутствии разрешений.</returns>
    [Fact]
    public async Task HandleAsync_AuthenticatedCheckerWithEmptyPermissions_AdminRole_ReturnsForbiddenWithoutCallingService()
    {
        // Аутентифицированный, но без единого разрешения checker не даёт создать администратора.
        var registration = new FakeUserRegistrationService();
        AdministrativeUserCreationResult outcome = CreateUser();
        registration.AdministrativeCreationOutcome = outcome;
        var permissionChecker = new FakePermissionChecker { IsAuthenticated = true };
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            permissionChecker);

        // Пустой набор разрешений даёт Forbidden до вызова порта.
        CreateUserResult result = await handler.HandleAsync(
            CreateValidCommand(UserRole.Admin),
            CancellationToken.None);

        // Проверяем бизнес-отказ, отсутствие вызовов порта и единственный запрос CreateAdmin.
        Assert.IsType<CreateUserResult.Forbidden>(result.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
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
        CreateUserCommandHandler handler = CreateHandler(
            registration,
            CreateCaller(Guid.NewGuid()),
            CreateAdministratorPermissionChecker());

        // Ожидаем ошибку контракта вызова до любого обращения к сервису.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(
                null!,
                CancellationToken.None));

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
            new FakePermissionChecker(),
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
            new FakePermissionChecker(),
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("currentUser", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующую проверку разрешений.
    /// </summary>
    [Fact]
    public void Constructor_NullPermissionChecker_ThrowsArgumentNullException()
    {
        // Передаём null вместо IPermissionChecker.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new CreateUserCommandHandler(
            new FakeUserRegistrationService(),
            CreateCaller(Guid.NewGuid()),
            null!,
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("permissionChecker", exception.ParamName);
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
            new FakePermissionChecker(),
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
    /// Для непустого идентификатора явно моделируется аутентифицированный администратор с ролью Admin.<br/>
    /// Для <see langword="null"/> и <see cref="Guid.Empty"/> контекст остаётся неаутентифицированным.<br/>
    /// SessionId всегда задан, чтобы тесты убедились: он не заменяет UserId и не влияет на аутентификацию.
    /// </remarks>
    private static FakeCurrentUser CreateCaller(Guid? userId)
    {
        // Заполняем сведения о текущем запросе явно, без назначения роли Admin по умолчанию.
        bool authenticated = userId is Guid id && id != Guid.Empty;

        return new FakeCurrentUser
        {
            UserId = userId,
            SessionId = Guid.NewGuid(),
            Role = authenticated ? UserRole.Admin : null,
            IsAuthenticated = authenticated
        };
    }

    /// <summary>
    /// Создаёт аутентифицированный checker администратора с обоими нужными сценарию разрешениями.
    /// </summary>
    /// <returns>Двойник с разрешениями Users.Create и Users.CreateAdmin.</returns>
    private static FakePermissionChecker CreateAdministratorPermissionChecker()
    {
        // Явно выдаём оба разрешения: роль Admin сама по себе не даёт прав в ручном двойнике.
        return new FakePermissionChecker { IsAuthenticated = true }
            .Grant(
                IdentityPermissions.Users.Create,
                IdentityPermissions.Users.CreateAdmin);
    }

    /// <summary>
    /// Создаёт бизнес-обработчик с фейковыми зависимостями и фиксированным временем.
    /// </summary>
    /// <param name="registration">Фейковый сервис регистрации.</param>
    /// <param name="currentUser">Фейковый текущий пользователь.</param>
    /// <param name="permissionChecker">Настраиваемая проверка системных разрешений.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync без валидации входа и декоратора авторизации.</returns>
    private static CreateUserCommandHandler CreateHandler(
        FakeUserRegistrationService registration,
        FakeCurrentUser currentUser,
        FakePermissionChecker permissionChecker)
    {
        // Время фиксируем, чтобы проверять передачу createdAtUtc без зависимости от системных часов.
        var timeProvider = new FakeTimeProvider(_createdAtUtc);

        return new CreateUserCommandHandler(
            registration,
            currentUser,
            permissionChecker,
            timeProvider);
    }
}

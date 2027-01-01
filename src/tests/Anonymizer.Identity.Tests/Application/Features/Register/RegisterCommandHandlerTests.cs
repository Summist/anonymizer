using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Register;

/// <summary>
/// Проверяет бизнес-сценарий самостоятельной регистрации на уровне Application: вызов порта и сборку результата.
/// </summary>
/// <remarks>
/// Транзакция, блокировка, проверка дублей и назначение роли принадлежат инфраструктуре и проверяются интеграционными тестами.<br/>
/// Здесь <see cref="IUserRegistrationService"/> заменён фейком, чтобы проверить только протокол обработчика.
/// </remarks>
public sealed class RegisterCommandHandlerTests
{
    /// <summary>
    /// Фиксированный момент создания учётной записи в UTC.
    /// </summary>
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        26,
        12,
        0,
        0,
        TimeSpan.Zero);

    /// <summary>
    /// Нормализованный email, который должен получить порт регистрации.
    /// </summary>
    private const string Email = "Reader@Example.Test";

    /// <summary>
    /// Нормализованный username, который должен получить порт регистрации.
    /// </summary>
    private const string Username = "reader.one";

    /// <summary>
    /// Исходный пароль с пробелами по краям: пробелы значимы и не должны обрезаться.
    /// </summary>
    private const string Password = "  registration test  ";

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
    /// Проверяет успешную регистрацию: порт получает нормализованный профиль и исходный пароль,
    /// а результат содержит DTO с ролью User.
    /// </summary>
    /// <returns>Задача проверки результата и аргументов порта.</returns>
    [Fact]
    public async Task HandleAsync_ValidCommand_ReturnsUserDtoWithUserRoleAndPassesNormalizedAccount()
    {
        // Готовим фейк, который вернёт заранее созданную доменную учётную запись.
        var registration = new FakeUserRegistrationService();
        User created = CreateUser();
        SelfRegistrationResult outcome = created;
        registration.RegistrationOutcome = outcome;
        RegisterCommandHandler handler = CreateHandler(registration);
        RegisterCommand command = CreateValidCommand();
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу в порт.
        RegisterResult result = await handler.HandleAsync(
            command,
            cancellation.Token);

        // Проверяем успешный исход и поля снимка созданной учётной записи.
        UserDto dto = Assert.IsType<UserDto>(result.Value);

        Assert.Equal(created.Id, dto.Id);
        Assert.Equal(Email, dto.Email);
        Assert.Equal(Username, dto.Username);
        Assert.Equal(UserRole.User, dto.Role);
        Assert.Equal(FirstName, dto.FirstName);
        Assert.Equal(LastName, dto.LastName);
        Assert.Equal(Patronymic, dto.Patronymic);

        // Самостоятельная регистрация не должна обращаться к административной операции порта.
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);

        // Проверяем нормализацию профиля, сохранение пробелов пароля, момент создания и токен отмены.
        UserAccountInput account = Assert.IsAssignableFrom<UserAccountInput>(registration.RequestedRegisterAccount);

        Assert.Equal(Email, account.Email);
        Assert.Equal(Username, account.Username);
        Assert.Equal(Password, account.Password);
        Assert.Equal(FirstName, account.FirstName);
        Assert.Equal(LastName, account.LastName);
        Assert.Equal(Patronymic, account.Patronymic);
        Assert.Equal(_createdAtUtc, registration.RequestedRegisterCreatedAtUtc);
        Assert.Equal(cancellation.Token, registration.RequestedRegisterCancellationToken);
    }

    /// <summary>
    /// Проверяет, что исход сервиса SetupRequired преобразуется в вариант результата команды SetupRequired.
    /// </summary>
    /// <returns>Задача проверки маппинга отказа.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsSetupRequired_ReturnsSetupRequired()
    {
        // Сервис сообщает, что до первичной настройки самостоятельная регистрация недоступна.
        SelfRegistrationResult outcome = new SelfRegistrationResult.SetupRequired();
        var registration = new FakeUserRegistrationService { RegistrationOutcome = outcome };
        RegisterCommandHandler handler = CreateHandler(registration);

        // Выполняем команду и проверяем, что отказ дошёл до результата сценария без исключения.
        RegisterResult result = await handler.HandleAsync(
            CreateValidCommand(),
            CancellationToken.None);

        // Ожидаем собственный вложенный вариант результата команды и ровно один вызов порта.
        Assert.IsType<RegisterResult.SetupRequired>(result.Value);
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что конфликт уникальности, возвращённый сервисом, мапится в RegistrationConflict.
    /// </summary>
    /// <returns>Задача проверки маппинга конфликта.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsConflict_ReturnsRegistrationConflict()
    {
        // Сервис сообщает, что email или username уже заняты.
        SelfRegistrationResult outcome = new RegistrationConflict();
        var registration = new FakeUserRegistrationService { RegistrationOutcome = outcome };
        RegisterCommandHandler handler = CreateHandler(registration);

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        RegisterResult result = await handler.HandleAsync(
            CreateValidCommand(),
            CancellationToken.None);

        // Конфликт возвращается общим типом RegistrationConflict без исключения.
        Assert.IsType<RegistrationConflict>(result.Value);
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что недоступность роли, возвращённая сервисом, мапится в RegistrationRoleUnavailable.
    /// </summary>
    /// <returns>Задача проверки маппинга недоступности роли.</returns>
    [Fact]
    public async Task HandleAsync_ServiceReturnsRoleUnavailable_ReturnsRegistrationRoleUnavailable()
    {
        // Сервис сообщает, что роль User отсутствует или повреждена.
        SelfRegistrationResult outcome = new RegistrationRoleUnavailable();
        var registration = new FakeUserRegistrationService { RegistrationOutcome = outcome };
        RegisterCommandHandler handler = CreateHandler(registration);

        // Выполняем команду и проверяем ожидаемый бизнес-отказ.
        RegisterResult result = await handler.HandleAsync(
            CreateValidCommand(),
            CancellationToken.None);

        // Недоступность роли возвращается без подмены конфликтом или успехом.
        Assert.IsType<RegistrationRoleUnavailable>(result.Value);
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый вызов не доходит до порта регистрации.
    /// </summary>
    /// <returns>Задача проверки предотмены.</returns>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeCallingService()
    {
        // Настраиваем успешный исход, чтобы ошибка обработчика проявилась как неожиданный успех, а не сбой фейка.
        var registration = new FakeUserRegistrationService();
        SelfRegistrationResult outcome = CreateUser();
        registration.RegistrationOutcome = outcome;
        RegisterCommandHandler handler = CreateHandler(registration);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Ожидаем отмену до обращения к сервису регистрации.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(
                CreateValidCommand(),
                cancellation.Token));

        // Побочных вызовов порта быть не должно.
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что техническое исключение сервиса регистрации пробрасывается без подмены результатом.
    /// </summary>
    /// <returns>Задача проверки проброса исключения.</returns>
    [Fact]
    public async Task HandleAsync_ServiceThrows_PropagatesException()
    {
        // Имитируем сбой внутри инфраструктуры при регистрации.
        var expected = new InvalidOperationException("Сбой регистрации.");
        var registration = new FakeUserRegistrationService { RegistrationException = expected };
        RegisterCommandHandler handler = CreateHandler(registration);

        // Исключение должно дойти до вызывающего кода без преобразования в бизнес-отказ.
        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                CreateValidCommand(),
                CancellationToken.None));

        // Сверяем исходное исключение и факт одного вызова порта.
        Assert.Same(expected, actual);
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующую команду до обращения к порту.
    /// </summary>
    /// <returns>Задача проверки контракта аргумента.</returns>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutCallingService()
    {
        // Создаём исправный обработчик и передаём null вместо команды.
        var registration = new FakeUserRegistrationService();
        RegisterCommandHandler handler = CreateHandler(registration);

        // Ожидаем ошибку контракта вызова до любого обращения к сервису.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(
                null!,
                CancellationToken.None));

        // Проверяем имя параметра и отсутствие вызовов порта.
        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий сервис регистрации.
    /// </summary>
    [Fact]
    public void Constructor_NullRegistrationService_ThrowsArgumentNullException()
    {
        // Передаём null вместо IUserRegistrationService.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new RegisterCommandHandler(
            null!,
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("registrationService", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий источник времени.
    /// </summary>
    [Fact]
    public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
    {
        // Передаём null вместо TimeProvider.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new RegisterCommandHandler(
            new FakeUserRegistrationService(),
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
    /// Создаёт команду самостоятельной регистрации с пробелами, которые должны нормализоваться.
    /// </summary>
    /// <returns>Команда с валидным, но не нормализованным профилем.</returns>
    private static RegisterCommand CreateValidCommand()
    {
        // Email, username и ФИО передаём с пробелами по краям и внутри ФИО; пароль остаётся исходным.
        return new RegisterCommand(
            "  Reader@Example.Test  ",
            "  reader.one  ",
            Password,
            "  Анна   Мария  ",
            "  Тестова  ",
            "  Ивановна  ");
    }

    /// <summary>
    /// Создаёт бизнес-обработчик с фейковым сервисом и фиксированным временем.
    /// </summary>
    /// <param name="registration">Фейковый сервис регистрации.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync без валидации входа.</returns>
    private static RegisterCommandHandler CreateHandler(FakeUserRegistrationService registration)
    {
        // Время фиксируем, чтобы проверять передачу createdAtUtc без зависимости от системных часов.
        var timeProvider = new FakeTimeProvider(_createdAtUtc);

        return new RegisterCommandHandler(
            registration,
            timeProvider);
    }
}

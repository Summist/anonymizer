using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using FluentValidation;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет сценарий первичной настройки на уровне Application: валидацию, вызов порта и сборку результата.
/// </summary>
/// <remarks>
/// Транзакция, блокировка и сохранение принадлежат инфраструктуре и проверяются интеграционными тестами.<br/>
/// Здесь <see cref="IInitialSetupService"/> заменён фейком, чтобы проверить только протокол обработчика.
/// </remarks>
public sealed class SetupCommandHandlerTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private const string _validEmail = "admin@example.test";
    private const string _validUsername = "admin";
    private const string _validPassword = "correct-horse-battery";
    private const string _validFirstName = "Иван";
    private const string _validLastName = "Иванов";
    private const string _validPatronymic = "Иванович";

    /// <summary>
    /// Проверяет успешный setup: сервис получает нормализованные данные, а результат содержит DTO с ролью Admin.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ValidCommand_CreatesAdministratorDto()
    {
        // Готовим фейк, который вернёт заранее созданного администратора.
        var setup = new FakeInitialSetupService();
        User administrator = CreateAdministrator();
        setup.Administrator = administrator;
        SetupCommandHandler handler = CreateHandler(setup);
        var command = new SetupCommand(
            "  admin@example.test  ",
            "  admin  ",
            "  correct-horse-battery  ",
            "  Иван  ",
            "  Иванов  ",
            "  Иванович  ");
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу в сервис.
        SetupResult result = await handler.HandleAsync(command, cancellation.Token);

        // Проверяем успешный исход и поля снимка созданного администратора.
        UserDto dto = Assert.IsType<UserDto>(result.Value);
        Assert.Equal(administrator.Id, dto.Id);
        Assert.Equal(_validEmail, dto.Email);
        Assert.Equal(_validUsername, dto.Username);
        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.Equal(_validFirstName, dto.FirstName);
        Assert.Equal(_validLastName, dto.LastName);
        Assert.Equal(_validPatronymic, dto.Patronymic);

        // Проверяем нормализацию и передачу всех аргументов, включая сохранность пароля и токен отмены.
        Assert.Equal(1, setup.CallCount);
        Assert.Equal(_validEmail, setup.RequestedEmail);
        Assert.Equal(_validUsername, setup.RequestedUsername);
        Assert.Equal("  correct-horse-battery  ", setup.RequestedPassword);
        Assert.Equal(_validFirstName, setup.RequestedFirstName);
        Assert.Equal(_validLastName, setup.RequestedLastName);
        Assert.Equal(_validPatronymic, setup.RequestedPatronymic);
        Assert.Equal(_createdAtUtc, setup.RequestedCreatedAtUtc);
        Assert.Equal(cancellation.Token, setup.RequestedCancellationToken);
    }

    /// <summary>
    /// Проверяет, что при уже существующих пользователях возвращается SetupAlreadyInitialized.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UsersAlreadyExist_ReturnsAlreadyInitialized()
    {
        // Сервис setup возвращает исход «уже инициализировано», когда пользователи существуют.
        var setup = new FakeInitialSetupService { Administrator = null };
        SetupCommandHandler handler = CreateHandler(setup);

        // Выполняем повторный setup.
        SetupResult result = await handler.HandleAsync(CreateValidCommand(), CancellationToken.None);

        // Ожидаем соответствующий исход; откат транзакции выполняет сервис.
        Assert.IsType<SetupAlreadyInitialized>(result.Value);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что ожидаемый отказ сервиса setup возвращается как InitialSetupFailed без исключения.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetupServiceReturnsFailure_ReturnsSameFailure()
    {
        // Сервис сообщает, что не смог назначить роль, ожидаемым вариантом union-результата.
        var setup = new FakeInitialSetupService
        {
            FailureReason = InitialSetupFailureReason.RoleAssignmentFailed
        };
        SetupCommandHandler handler = CreateHandler(setup);

        // Выполняем команду и проверяем, что причина отказа дошла до результата сценария.
        SetupResult result = await handler.HandleAsync(CreateValidCommand(), CancellationToken.None);

        // Исключения нет, а причина отказа сохранена без изменений.
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);
        Assert.Equal(InitialSetupFailureReason.RoleAssignmentFailed, failed.Reason);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что невалидный ввод возвращает ValidationFailed с полями в camelCase и не вызывает сервис.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InvalidInput_ReturnsValidationFailedWithoutCallingSetup()
    {
        // Email не соответствует формату, пароль короче минимума; остальные поля валидны.
        var setup = new FakeInitialSetupService();
        SetupCommandHandler handler = CreateHandler(setup);
        var command = new SetupCommand(
            "not-an-email",
            _validUsername,
            "short",
            _validFirstName,
            _validLastName,
            _validPatronymic);

        // Выполняем команду; сервис создания администратора не должен вызываться.
        SetupResult result = await handler.HandleAsync(command, CancellationToken.None);

        // Проверяем преобразование ошибок FluentValidation в ошибки Application.
        ValidationFailed failed = Assert.IsType<ValidationFailed>(result.Value);
        Assert.Collection(
            failed.Errors,
            error =>
            {
                Assert.Equal("email", error.Field);
                Assert.Equal("Укажите корректный email.", error.Message);
            },
            error =>
            {
                Assert.Equal("password", error.Field);
                Assert.Equal("Пароль должен содержать от 12 до 128 символов.", error.Message);
            });

        // Сервис не должен быть тронут при ошибках валидации.
        Assert.Equal(0, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый вызов не доходит до валидации и сервиса создания администратора.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeValidationAndSetup()
    {
        // Отменяем токен до вызова обработчика.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var setup = new FakeInitialSetupService();
        SetupCommandHandler handler = CreateHandler(setup);

        // Ожидаем отмену без обращения к сервису setup.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(CreateValidCommand(), cancellation.Token));

        // Побочных эффектов быть не должно.
        Assert.Equal(0, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что отсутствие email у созданного администратора даёт отказ InvalidEmail до возврата DTO.
    /// </summary>
    /// <param name="email">Отсутствующее или пробельное значение email.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_CreatedAdministratorWithoutEmail_ReturnsInvalidEmailFailure(string? email)
    {
        // Подменяем email созданной учётной записи, имитируя несогласованность данных из хранилища.
        var setup = new FakeInitialSetupService();
        User administrator = CreateAdministrator();
        administrator.Email = email;
        setup.Administrator = administrator;
        SetupCommandHandler handler = CreateHandler(setup);

        // Ожидаем ожидаемый отказ до формирования DTO, без исключения.
        SetupResult result = await handler.HandleAsync(CreateValidCommand(), CancellationToken.None);

        // Проверяем причину отказа и факт вызова сервиса.
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);
        Assert.Equal(InitialSetupFailureReason.InvalidEmail, failed.Reason);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что отсутствие username у созданного администратора даёт отказ InvalidUsername до возврата DTO.
    /// </summary>
    /// <param name="username">Отсутствующее или пробельное значение username.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_CreatedAdministratorWithoutUsername_ReturnsInvalidUsernameFailure(string? username)
    {
        // Подменяем username созданной учётной записи, имитируя несогласованность данных из хранилища.
        var setup = new FakeInitialSetupService();
        User administrator = CreateAdministrator();
        administrator.UserName = username;
        setup.Administrator = administrator;
        SetupCommandHandler handler = CreateHandler(setup);

        // Ожидаем ожидаемый отказ до формирования DTO, без исключения.
        SetupResult result = await handler.HandleAsync(CreateValidCommand(), CancellationToken.None);

        // Проверяем причину отказа и факт вызова сервиса.
        InitialSetupFailed failed = Assert.IsType<InitialSetupFailed>(result.Value);
        Assert.Equal(InitialSetupFailureReason.InvalidUsername, failed.Reason);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение сервиса setup пробрасывается вызывающему коду без подмены ожидаемым исходом.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetupServiceThrows_PropagatesException()
    {
        // Имитируем сбой внутри инфраструктуры при создании администратора.
        var setup = new FakeInitialSetupService
        {
            ExceptionToThrow = new InvalidOperationException("Сбой создания администратора.")
        };
        SetupCommandHandler handler = CreateHandler(setup);

        // Исключение должно дойти до вызывающего кода без подмены ожидаемым исходом.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(CreateValidCommand(), CancellationToken.None));

        // Проверяем исходное сообщение и факт вызова сервиса.
        Assert.Equal("Сбой создания администратора.", exception.Message);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена внутри сервиса setup пробрасывается как отмена без подмены результатом.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetupServiceThrowsOperationCanceled_PropagatesCancellation()
    {
        // Имитируем отмену во время создания администратора.
        var cancellation = new OperationCanceledException("Операция отменена.");
        var setup = new FakeInitialSetupService { ExceptionToThrow = cancellation };
        SetupCommandHandler handler = CreateHandler(setup);

        // Исключение отмены должно дойти до вызывающего кода без подмены результатом.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(CreateValidCommand(), CancellationToken.None));

        // Проверяем исходное исключение и факт вызова сервиса.
        Assert.Same(cancellation, exception);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий валидатор.
    /// </summary>
    [Fact]
    public void Constructor_NullValidator_ThrowsArgumentNullException()
    {
        // Передаём null вместо валидатора при остальных корректных зависимостях.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new SetupCommandHandler(
            null!,
            new FakeInitialSetupService(),
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("validator", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий сервис первичной настройки.
    /// </summary>
    [Fact]
    public void Constructor_NullSetupService_ThrowsArgumentNullException()
    {
        // Передаём null вместо IInitialSetupService.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new SetupCommandHandler(
            new SetupCommandValidator(),
            null!,
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("setup", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий источник времени.
    /// </summary>
    [Fact]
    public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
    {
        // Передаём null вместо TimeProvider.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new SetupCommandHandler(
            new SetupCommandValidator(),
            new FakeInitialSetupService(),
            null!));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("timeProvider", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующую команду до обращения к зависимостям.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutCallingSetup()
    {
        // Создаём исправный обработчик и передаём null вместо команды.
        var setup = new FakeInitialSetupService();
        SetupCommandHandler handler = CreateHandler(setup);

        // Ожидаем ошибку контракта до валидации и вызова сервиса.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));

        // Проверяем, что исключение указывает на конкретный параметр, и отсутствие вызова сервиса.
        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, setup.CallCount);
    }

    /// <summary>
    /// Создаёт корректного администратора с фиксированными полями для фейкового сервиса.
    /// </summary>
    /// <returns>Активная учётная запись с валидным профилем.</returns>
    private static User CreateAdministrator()
    {
        // Домен создаёт администратора с тем же профилем, что и команда по умолчанию.
        Result<User, OperationError> result = User.Create(
            _validEmail,
            _validUsername,
            _validFirstName,
            _validLastName,
            _validPatronymic,
            _createdAtUtc);

        // Фейку нужен созданный администратор; успешный вариант фабрики должен содержать сущность User.
        return Assert.IsType<User>(result.Value);
    }

    /// <summary>
    /// Создаёт корректную команду первичной настройки с фиксированными значениями.
    /// </summary>
    /// <returns>Команда, проходящая валидацию.</returns>
    private static SetupCommand CreateValidCommand()
    {
        // Передаём валидные значения всех полей без лишних пробелов.
        return new SetupCommand(
            _validEmail,
            _validUsername,
            _validPassword,
            _validFirstName,
            _validLastName,
            _validPatronymic);
    }

    /// <summary>
    /// Создаёт обработчик с реальным валидатором, фейковым сервисом и фиксированным временем.
    /// </summary>
    /// <param name="setup">Фейковый сервис первичной настройки.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync.</returns>
    private static SetupCommandHandler CreateHandler(FakeInitialSetupService setup)
    {
        // Валидатор используем настоящий: так проверяется связка валидатор → ValidationFailed → обработчик.
        IValidator<SetupCommand> validator = new SetupCommandValidator();

        // Время фиксируем, чтобы проверять передачу createdAtUtc без зависимости от системных часов.
        var timeProvider = new FakeTimeProvider(_createdAtUtc);

        return new SetupCommandHandler(validator, setup, timeProvider);
    }
}

using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Tests.Application.Fakes;

using FluentValidation;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет сценарий первичной настройки: создание первого администратора и работу с транзакцией.
/// </summary>
public sealed class SetupCommandHandlerTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _commitEvents = ["begin", "setup", "commit", "dispose"];
    private static readonly string[] _rollbackEvents = ["begin", "setup", "dispose"];
    private static readonly string[] _beginOnlyEvents = ["begin"];

    private const string _validEmail = "admin@example.test";
    private const string _validPassword = "correct-horse-battery";

    /// <summary>
    /// Проверяет успешный setup: администратор создаётся в транзакции, результат содержит DTO с ролью Admin.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ValidCommand_CreatesAdministratorAndCommitsTransaction()
    {
        // Готовим фейки с общим журналом событий и заранее созданного администратора.
        var unitOfWork = new FakeUnitOfWork();
        var administrator = User.Create(_validEmail, _createdAtUtc);
        var setup = new FakeInitialSetupService(unitOfWork.Events) { Administrator = administrator };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);
        var command = new SetupCommand("  admin@example.test  ", "  correct-horse-battery  ");
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу во все зависимости.
        SetupResult result = await handler.HandleAsync(command, cancellation.Token);

        // Проверяем успешный исход и поля снимка созданного администратора.
        UserDto dto = Assert.IsType<UserDto>(result.Value);
        Assert.Equal(administrator.Id, dto.Id);
        Assert.Equal(_validEmail, dto.Email);
        Assert.Equal(UserRole.Admin, dto.Role);

        // Проверяем нормализацию email, сохранность пароля и момент времени, переданные сервису setup.
        Assert.Equal(1, setup.CallCount);
        Assert.Equal(_validEmail, setup.RequestedEmail);
        Assert.Equal("  correct-horse-battery  ", setup.RequestedPassword);
        Assert.Equal(_createdAtUtc, setup.RequestedCreatedAtUtc);
        Assert.Equal(cancellation.Token, setup.RequestedCancellationToken);

        // Проверяем, что транзакция была открыта до создания и зафиксирована после него.
        Assert.Equal(_commitEvents, unitOfWork.Events);
        Assert.Equal(1, unitOfWork.BeginTransactionCount);
        Assert.Equal(cancellation.Token, unitOfWork.RequestedCancellationToken);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(1, unitOfWork.LastScope.CommitCount);
        Assert.Equal(cancellation.Token, unitOfWork.LastScope.RequestedCommitCancellationToken);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
    }

    /// <summary>
    /// Проверяет, что при уже существующих пользователях возвращается SetupAlreadyInitialized без фиксации.
    /// </summary>
    [Fact]
    public async Task HandleAsync_UsersAlreadyExist_ReturnsSetupAlreadyInitializedWithoutCommit()
    {
        // Сервис setup возвращает null, что по контракту означает уже выполненную настройку.
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events) { Administrator = null };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Выполняем повторный setup.
        SetupResult result = await handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None);

        // Ожидаем ожидаемый исход, откат пустой транзакции через освобождение области и отсутствие коммита.
        Assert.IsType<SetupAlreadyInitialized>(result.Value);
        Assert.Equal(1, setup.CallCount);
        Assert.Equal(_rollbackEvents, unitOfWork.Events);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(0, unitOfWork.LastScope.CommitCount);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
    }

    /// <summary>
    /// Проверяет, что невалидный ввод возвращает ValidationFailed с полями в camelCase и не открывает транзакцию.
    /// </summary>
    [Fact]
    public async Task HandleAsync_InvalidInput_ReturnsValidationFailedWithoutOpeningTransaction()
    {
        // Оба поля невалидны: email не соответствует формату, пароль короче минимума.
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events);
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Выполняем команду; транзакция и сервис setup не должны вызываться.
        SetupResult result = await handler.HandleAsync(new SetupCommand("not-an-email", "short"), CancellationToken.None);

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

        // Ни одна изменяющая зависимость не должна быть тронута.
        Assert.Equal(0, setup.CallCount);
        Assert.Equal(0, unitOfWork.BeginTransactionCount);
        Assert.Null(unitOfWork.LastScope);
        Assert.Empty(unitOfWork.Events);
    }

    /// <summary>
    /// Проверяет, что заранее отменённый вызов не валидируется и не открывает транзакцию.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreCanceledToken_ThrowsOperationCanceledBeforeValidationAndTransaction()
    {
        // Отменяем токен до вызова обработчика.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events);
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Ожидаем отмену без обращения к валидатору, часам, UoW и сервису setup.
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), cancellation.Token));

        // Побочных эффектов быть не должно.
        Assert.Equal(0, setup.CallCount);
        Assert.Equal(0, unitOfWork.BeginTransactionCount);
        Assert.Empty(unitOfWork.Events);
    }

    /// <summary>
    /// Проверяет, что отсутствие email у созданного администратора приводит к InvalidEmail до коммита.
    /// </summary>
    /// <param name="email">Отсутствующее или пробельное значение email.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_CreatedAdministratorWithoutEmail_ThrowsInvalidEmailWithoutCommit(string? email)
    {
        // Подменяем email созданной учётной записи, имитируя несогласованность данных из хранилища.
        var unitOfWork = new FakeUnitOfWork();
        var administrator = User.Create(_validEmail, _createdAtUtc);
        administrator.Email = email;
        var setup = new FakeInitialSetupService(unitOfWork.Events) { Administrator = administrator };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Ожидаем типизированную доменную ошибку до фиксации транзакции.
        IdentityDomainException exception = await Assert.ThrowsAsync<IdentityDomainException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None));

        // Проверяем код ошибки и откат: коммита не было, область освобождена.
        Assert.Equal(IdentityDomainErrorCode.InvalidEmail, exception.Code);
        Assert.Equal(_rollbackEvents, unitOfWork.Events);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(0, unitOfWork.LastScope.CommitCount);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
    }

    /// <summary>
    /// Проверяет, что исключение сервиса setup пробрасывается, а транзакция освобождается без коммита.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetupServiceThrows_PropagatesExceptionAndRollsBackTransaction()
    {
        // Имитируем сбой внутри инфраструктуры при создании администратора.
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events)
        {
            ExceptionToThrow = new InvalidOperationException("Сбой создания администратора.")
        };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Исключение должно дойти до вызывающего кода без подмены ожидаемым исходом.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None));

        // Проверяем исходное сообщение, отсутствие коммита и освобождение области.
        Assert.Equal("Сбой создания администратора.", exception.Message);
        Assert.Equal(_rollbackEvents, unitOfWork.Events);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(0, unitOfWork.LastScope.CommitCount);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
    }

    /// <summary>
    /// Проверяет, что отмена операции внутри сервиса setup пробрасывается, а транзакция освобождается без коммита.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetupServiceThrowsOperationCanceled_PropagatesCancellationAndRollsBack()
    {
        // Имитируем отмену во время создания администратора.
        var cancellation = new OperationCanceledException("Операция отменена.");
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events) { ExceptionToThrow = cancellation };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Исключение отмены должно дойти до вызывающего кода без подмены результатом.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None));

        // Проверяем исходное исключение, отсутствие коммита и освобождение области.
        Assert.Same(cancellation, exception);
        Assert.Equal(_rollbackEvents, unitOfWork.Events);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(0, unitOfWork.LastScope.CommitCount);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
    }

    /// <summary>
    /// Проверяет, что ошибка открытия транзакции пробрасывается до вызова сервиса setup.
    /// </summary>
    [Fact]
    public async Task HandleAsync_BeginTransactionThrows_PropagatesExceptionWithoutCallingSetup()
    {
        // Имитируем недоступность базы данных при открытии транзакции.
        var unitOfWork = new FakeUnitOfWork
        {
            BeginException = new InvalidOperationException("Не удалось открыть транзакцию.")
        };
        var setup = new FakeInitialSetupService(unitOfWork.Events);
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Ожидаем исходное исключение и отсутствие создания администратора.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None));

        // Проверяем, что сервис не вызывался, а область транзакции не создавалась.
        Assert.Equal("Не удалось открыть транзакцию.", exception.Message);
        Assert.Equal(0, setup.CallCount);
        Assert.Equal(1, unitOfWork.BeginTransactionCount);
        Assert.Null(unitOfWork.LastScope);
        Assert.Equal(_beginOnlyEvents, unitOfWork.Events);
    }

    /// <summary>
    /// Проверяет, что ошибка фиксации транзакции пробрасывается, а область освобождается.
    /// </summary>
    [Fact]
    public async Task HandleAsync_CommitThrows_PropagatesExceptionAndDisposesTransaction()
    {
        // Имитируем ошибку сервера при фиксации уже выполненных изменений.
        var unitOfWork = new FakeUnitOfWork
        {
            CommitException = new InvalidOperationException("Не удалось зафиксировать транзакцию.")
        };
        var setup = new FakeInitialSetupService(unitOfWork.Events)
        {
            Administrator = User.Create(_validEmail, _createdAtUtc)
        };
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Ожидаем исходное исключение фиксации.
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new SetupCommand(_validEmail, _validPassword), CancellationToken.None));

        // Проверяем, что попытка коммита была, а область всё равно освобождена.
        Assert.Equal("Не удалось зафиксировать транзакцию.", exception.Message);
        Assert.Equal(_commitEvents, unitOfWork.Events);
        Assert.NotNull(unitOfWork.LastScope);
        Assert.Equal(1, unitOfWork.LastScope.CommitCount);
        Assert.Equal(1, unitOfWork.LastScope.DisposeCount);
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
            new FakeUnitOfWork(),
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
            new FakeUnitOfWork(),
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("setup", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующую единицу работы.
    /// </summary>
    [Fact]
    public void Constructor_NullUnitOfWork_ThrowsArgumentNullException()
    {
        // Передаём null вместо IUnitOfWork.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new SetupCommandHandler(
            new SetupCommandValidator(),
            new FakeInitialSetupService(),
            null!,
            new FakeTimeProvider(_createdAtUtc)));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("unitOfWork", exception.ParamName);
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
            new FakeUnitOfWork(),
            null!));

        // Проверяем, что исключение указывает на конкретный параметр.
        Assert.Equal("timeProvider", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что обработчик отклоняет отсутствующую команду до обращения к зависимостям.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NullCommand_ThrowsArgumentNullExceptionWithoutSideEffects()
    {
        // Создаём исправный обработчик и передаём null вместо команды.
        var unitOfWork = new FakeUnitOfWork();
        var setup = new FakeInitialSetupService(unitOfWork.Events);
        SetupCommandHandler handler = CreateHandler(setup, unitOfWork);

        // Ожидаем ошибку контракта до валидации и открытия транзакции.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.HandleAsync(null!, CancellationToken.None));

        // Проверяем, что исключение указывает на конкретный параметр, и отсутствие побочных эффектов.
        Assert.Equal("command", exception.ParamName);
        Assert.Equal(0, setup.CallCount);
        Assert.Equal(0, unitOfWork.BeginTransactionCount);
        Assert.Empty(unitOfWork.Events);
    }

    /// <summary>
    /// Создаёт обработчик с реальным валидатором, фейковыми зависимостями и фиксированным временем.
    /// </summary>
    /// <param name="setup">Фейковый сервис первичной настройки.</param>
    /// <param name="unitOfWork">Фейковая единица работы.</param>
    /// <returns>Обработчик, готовый к вызову HandleAsync.</returns>
    private static SetupCommandHandler CreateHandler(
        FakeInitialSetupService setup,
        FakeUnitOfWork unitOfWork)
    {
        // Валидатор используем настоящий: так проверяется связка валидатор → ValidationFailed → обработчик.
        IValidator<SetupCommand> validator = new SetupCommandValidator();

        // Время фиксируем, чтобы проверять передачу createdAtUtc без зависимости от системных часов.
        var timeProvider = new FakeTimeProvider(_createdAtUtc);

        return new SetupCommandHandler(validator, setup, unitOfWork, timeProvider);
    }
}

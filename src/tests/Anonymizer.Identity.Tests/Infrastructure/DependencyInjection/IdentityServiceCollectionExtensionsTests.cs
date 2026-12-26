using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Tests.Application.Fakes;

using FluentValidation;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет централизованную регистрацию модуля Identity и прохождение сценариев через единый IPipeline без PostgreSQL.
/// </summary>
public sealed class IdentityServiceCollectionExtensionsTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=anonymizer_identity_registration_tests;Username=unused;Password=unused;Timeout=1";

    /// <summary>
    /// Проверяет, что реальная регистрация модуля подключает Setup к валидируемому конвейеру и скрывает внутренние компоненты.
    /// </summary>
    [Fact]
    public async Task AddIdentityModule_SetupPipeline_ValidatesRealCommandAndHidesInnerComponents()
    {
        // Регистрируем модуль с заведомо недоступной БД: невалидная команда не должна пытаться открыть соединение.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Получаем публичный конвейер Setup и его настоящий валидатор из DI.
        IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>();
        IValidator<SetupCommand> validator = Assert.Single(
            scope.ServiceProvider.GetServices<IValidator<SetupCommand>>());
        Assert.IsType<SetupCommandValidator>(validator);

        // Невалидный ввод останавливается декоратором с внешним ValidationFailed и не доходит до БД.
        Result<SetupResult, ValidationFailed> outer = await pipeline.ExecuteAsync(
            new SetupCommand("not-an-email", "admin", "short", "Иван", "Иванов"),
            CancellationToken.None);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(outer.Value);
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

        // Внутренние обработчик, адаптер и декоратор не доступны как обычные сервисы контейнера.
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<SetupCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<SetupCommand, SetupResult>>());
    }

    /// <summary>
    /// Проверяет, что реальная регистрация Login использует валидатор и не вызывает порты при невалидном вводе.
    /// </summary>
    [Fact]
    public async Task AddIdentityModule_LoginPipeline_WithFakePorts_ValidatesBeforeCallingPorts()
    {
        // Модуль не содержит реализаций портов Login, поэтому тест подставляет их управляемые фейки.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var tokens = new FakeSessionTokenService();
        var sessions = new FakeSessionRepository();
        var unitOfWork = new FakeIdentityUnitOfWork();
        services.AddSingleton<IUserRepository>(users);
        services.AddSingleton<IPasswordVerifier>(passwords);
        services.AddSingleton<ISessionTokenService>(tokens);
        services.AddSingleton<ISessionRepository>(sessions);
        services.AddSingleton<IIdentityUnitOfWork>(unitOfWork);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Получаем валидируемый конвейер Login и убеждаемся, что зарегистрирован настоящий валидатор входа.
        IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>>();
        IValidator<LoginCommand> validator = Assert.Single(
            scope.ServiceProvider.GetServices<IValidator<LoginCommand>>());
        Assert.IsType<LoginCommandValidator>(validator);

        // Некорректный email и пустой пароль дают внешние ошибки полей без обращений к портам и БД.
        Result<LoginResult, ValidationFailed> outer = await pipeline.ExecuteAsync(
            new LoginCommand("not-an-email", ""),
            CancellationToken.None);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(outer.Value);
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
                Assert.Equal("Укажите пароль.", error.Message);
            });
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, tokens.IssueCallCount);
        Assert.Equal(0, sessions.AddCallCount);
        Assert.Equal(0, unitOfWork.SaveCallCount);
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<LoginCommandHandler>());
    }

    /// <summary>
    /// Проверяет, что GetCurrentUser зарегистрирован без валидационной обёртки и возвращает бизнес-результат напрямую.
    /// </summary>
    [Fact]
    public async Task AddIdentityModule_GetCurrentUserPipeline_WithFakePorts_ReturnsBusinessResultDirectly()
    {
        // Подставляем отсутствующие в инфраструктуре порты GetCurrentUser, не создавая фиктивных production-регистраций.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        var currentUser = new FakeCurrentUser();
        var reader = new FakeUserProfileReader();
        services.AddSingleton<ICurrentUser>(currentUser);
        services.AddSingleton<IUserProfileReader>(reader);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Резолвим конвейер без внешнего Result<..., ValidationFailed>.
        IPipeline<GetCurrentUserQuery, GetCurrentUserResult> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<GetCurrentUserQuery, GetCurrentUserResult>>();
        GetCurrentUserResult result = await pipeline.ExecuteAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Без аутентификации бизнес-обработчик сразу возвращает Unauthenticated без чтения профиля.
        Assert.IsType<GetCurrentUserResult.Unauthenticated>(result.Value);
        Assert.Equal(0, reader.CallCount);
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, ValidationFailed>>>());
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<GetCurrentUserQueryHandler>());
    }

    /// <summary>
    /// Проверяет scoped lifetime конвейера Setup, валидатора, контекста, менеджера и сервиса настройки.
    /// </summary>
    [Fact]
    public async Task AddIdentityModule_RegistersPipelineValidatorsAndIdentityServicesAsScoped()
    {
        // Создаём два независимых scope, имитирующих два запроса.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        await using AsyncServiceScope firstScope = provider.CreateAsyncScope();
        await using AsyncServiceScope secondScope = provider.CreateAsyncScope();

        // В одном scope конвейер и валидатор — те же экземпляры, а в другом — новые.
        IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>> firstPipeline =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>();
        IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>> repeatedFirstPipeline =
            firstScope.ServiceProvider.GetRequiredService<
                IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>();
        IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>> secondPipeline =
            secondScope.ServiceProvider.GetRequiredService<
                IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>();
        IValidator<SetupCommand> firstValidator = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SetupCommand>>());
        IValidator<SetupCommand> repeatedFirstValidator = Assert.Single(
            firstScope.ServiceProvider.GetServices<IValidator<SetupCommand>>());
        IValidator<SetupCommand> secondValidator = Assert.Single(
            secondScope.ServiceProvider.GetServices<IValidator<SetupCommand>>());
        Assert.Same(firstPipeline, repeatedFirstPipeline);
        Assert.NotSame(firstPipeline, secondPipeline);
        Assert.Same(firstValidator, repeatedFirstValidator);
        Assert.NotSame(firstValidator, secondValidator);

        // Сервисы Identity сохраняют scoped lifetime внутри запроса и различаются между запросами.
        IInitialSetupService firstSetup = firstScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        IInitialSetupService repeatedFirstSetup = firstScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        IInitialSetupService secondSetup = secondScope.ServiceProvider.GetRequiredService<IInitialSetupService>();
        Assert.Same(firstSetup, repeatedFirstSetup);
        Assert.NotSame(firstSetup, secondSetup);

        // DbContext и UserManager не разделяются между запросами.
        IdentityDbContext firstContext = firstScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IdentityDbContext repeatedFirstContext = firstScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IdentityDbContext secondContext = secondScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        UserManager<User> firstUserManager = firstScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        UserManager<User> repeatedFirstUserManager =
            firstScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        UserManager<User> secondUserManager = secondScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.Same(firstContext, repeatedFirstContext);
        Assert.NotSame(firstContext, secondContext);
        Assert.Same(firstUserManager, repeatedFirstUserManager);
        Assert.NotSame(firstUserManager, secondUserManager);

        // Источник времени — singleton, поэтому доступен из обоих scope как один экземпляр.
        TimeProvider firstTime = firstScope.ServiceProvider.GetRequiredService<TimeProvider>();
        TimeProvider secondTime = secondScope.ServiceProvider.GetRequiredService<TimeProvider>();
        Assert.Same(TimeProvider.System, firstTime);
        Assert.Same(firstTime, secondTime);
    }

    /// <summary>
    /// Проверяет, что при подстановке всех отсутствующих production-портов граф зависимостей модуля валиден целиком.
    /// </summary>
    [Fact]
    public void AddIdentityModule_WithAllFakePortsReplaced_PassesValidateOnBuild()
    {
        // Подставляем управляемые замены только для портов, которых ещё нет в Infrastructure.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        services.AddSingleton<IUserRepository>(new FakeUserRepository());
        services.AddSingleton<IPasswordVerifier>(new FakePasswordVerifier());
        services.AddSingleton<ISessionTokenService>(new FakeSessionTokenService());
        services.AddSingleton<ISessionRepository>(new FakeSessionRepository());
        services.AddSingleton<IIdentityUnitOfWork>(new FakeIdentityUnitOfWork());
        services.AddSingleton<ICurrentUser>(new FakeCurrentUser());
        services.AddSingleton<IUserProfileReader>(new FakeUserProfileReader());

        // ValidateOnBuild проверяет все регистрации, включая keyed-обработчики, до первого разрешения.
        var strictOptions = new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true };
        using ServiceProvider provider = services.BuildServiceProvider(strictOptions);
        using IServiceScope scope = provider.CreateScope();

        // Все три публичных конвейера разрешаются из строгого контейнера, внутренние обработчики остаются скрыты.
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>>());
    }

    /// <summary>
    /// Создаёт параметры проверки scope-зависимостей контейнера.
    /// </summary>
    /// <returns>Параметры с включённой проверкой scopes.</returns>
    private static ServiceProviderOptions CreateProviderOptions()
    {
        // ValidateOnBuild не включаем: отсутствующие инфраструктурные порты Login известны и проверяются отдельно.
        return new ServiceProviderOptions { ValidateScopes = true };
    }
}

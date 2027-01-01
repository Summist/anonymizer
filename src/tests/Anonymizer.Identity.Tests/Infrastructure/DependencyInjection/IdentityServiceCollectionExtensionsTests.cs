using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Tests.Application.Fakes;
using Anonymizer.Infrastructure.DependencyInjection;

using FluentValidation;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет централизованную регистрацию модуля Identity, lifetimes, строгую валидацию DI
/// и прохождение сценариев через единый IPipeline с внешним <c>Result&lt;TResult, PipelineError&gt;</c> без PostgreSQL.
/// </summary>
public sealed class IdentityServiceCollectionExtensionsTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=anonymizer_identity_registration_tests;Username=unused;Password=unused;Timeout=1";

    /// <summary>
    /// Проверяет отказ до открытия соединения для отсутствующего или неверного секрета.
    /// </summary>
    /// <returns>Задача проверки настоящего конвейера первичной настройки без доступной базы.</returns>
    [Fact]
    public async Task SetupPipeline_UnverifiedSecret_RejectsBeforeDatabaseAccess()
    {
        // Используем только синтетические значения. Даже совпадающий некорректный секрет не даёт доступ.
        string secret = new string(
            'A',
            64);
        (string? Configured, string? Provided)[] cases =
        [
            (null, secret), ("", ""), ("   ", "   "), ("short", "short"),
            (new string(
                'Z',
                64), new string(
                'Z',
                64)),
            (secret, null), (secret, ""), (secret, "   "), (secret, secret + " "),
            (secret, new string(
                'a',
                64)), (secret, secret[..63] + "B")
        ];

        foreach ((string? configured, string? provided) in cases)
        {
            // При отсутствии конфигурации модуль должен разрешаться, но первичная настройка закрыта.
            var services = new ServiceCollection();

            if (configured is not null)
            {
                services.AddSingleton<IConfiguration>(_ => new ConfigurationManager { ["Identity:SetupSecret"] = configured });
            }

            services.AddIdentityModule(UnusedConnectionString);
            await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
            var command = new SetupCommand(
                "owner@example.test",
                "owner",
                "owner-test-password",
                "Иван",
                "Тестов",
                setupSecret: provided!);

            // Попытка открыть транзакцию приведёт к ошибке подключения вместо ожидаемого отказа.
            Result<SetupResult, PipelineError> outer = await pipeline.ExecuteAsync(
                command,
                CancellationToken.None);

            if (string.IsNullOrWhiteSpace(provided))
            {
                PipelineError error = Assert.IsType<PipelineError>(outer.Value);
                ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

                Assert.Equal("setupSecret", Assert.Single(failed.Errors).Field);
            }
            else
            {
                SetupResult result = Assert.IsType<SetupResult>(outer.Value);
                InitialSetupFailed failure = Assert.IsType<InitialSetupFailed>(result.Value);

                Assert.Equal(InitialSetupFailureReason.InvalidSetupSecret, failure.Reason);
            }

            // Прямой вызов порта тоже обязан отклонить любой неверный секрет до доступа к БД.
            IInitialSetupService setup = scope.ServiceProvider.GetRequiredService<IInitialSetupService>();
            InitialSetupResult direct = await setup.TryCreateAdministratorAsync(
                "owner@example.test",
                "owner",
                "owner-test-password",
                "Иван",
                "Тестов",
                null,
                provided,
                DateTimeOffset.UtcNow,
                CancellationToken.None);

            Assert.Equal(
                InitialSetupFailureReason.InvalidSetupSecret,
                Assert.IsType<InitialSetupFailed>(direct.Value).Reason);
        }
    }

    /// <summary>
    /// Проверяет, что реальная регистрация модуля подключает Setup к валидируемому конвейеру и скрывает внутренние компоненты.
    /// </summary>
    /// <returns>Задача проверки конвейера первичной настройки.</returns>
    [Fact]
    public async Task AddIdentityModule_SetupPipeline_ValidatesRealCommandAndHidesInnerComponents()
    {
        // Регистрируем модуль с заведомо недоступной БД: невалидная команда не должна пытаться открыть соединение.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Получаем публичный конвейер Setup и его настоящий валидатор из DI.
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
        IValidator<SetupCommand> validator = Assert.Single(
            scope.ServiceProvider.GetServices<IValidator<SetupCommand>>());

        Assert.IsType<SetupCommandValidator>(validator);

        // Невалидный ввод останавливается декоратором с PipelineError.ValidationFailed и не доходит до БД.
        Result<SetupResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new SetupCommand(
                "not-an-email",
                "admin",
                "short",
                "Иван",
                "Иванов",
                setupSecret: new string(
                    'A',
                    64)),
            CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Collection(
            failed.Errors,
            fieldError =>
            {
                Assert.Equal("email", fieldError.Field);
                Assert.Equal("Укажите корректный email.", fieldError.Message);
            },
            fieldError =>
            {
                Assert.Equal("password", fieldError.Field);
                Assert.Equal("Пароль должен содержать от 12 до 128 символов.", fieldError.Message);
            });

        // Внутренние обработчик, адаптер и декораторы не доступны как обычные сервисы контейнера.
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<SetupCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<CommandHandlerAdapter<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>>());
    }

    /// <summary>
    /// Проверяет, что Login с реальными адаптерами валидирует ввод до обращения к портам и скрывает внутренние компоненты.
    /// </summary>
    /// <returns>Задача проверки конвейера входа.</returns>
    [Fact]
    public async Task AddIdentityModule_LoginPipeline_ValidatesBeforeCallingRealPorts()
    {
        // Все порты входа зарегистрированы production-реализациями; невалидный ввод не должен трогать БД.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Получаем валидируемый конвейер Login и убеждаемся, что зарегистрирован настоящий валидатор входа.
        IPipeline<LoginCommand, Result<LoginResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<LoginCommand, Result<LoginResult, PipelineError>>>();
        IValidator<LoginCommand> validator = Assert.Single(
            scope.ServiceProvider.GetServices<IValidator<LoginCommand>>());

        Assert.IsType<LoginCommandValidator>(validator);

        // Некорректный email и пустой пароль дают PipelineError.ValidationFailed без обращений к БД.
        Result<LoginResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new LoginCommand(
                "not-an-email",
                ""),
            CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Collection(
            failed.Errors,
            fieldError =>
            {
                Assert.Equal("email", fieldError.Field);
                Assert.Equal("Укажите корректный email.", fieldError.Message);
            },
            fieldError =>
            {
                Assert.Equal("password", fieldError.Field);
                Assert.Equal("Укажите пароль.", fieldError.Message);
            });
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<LoginCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<CommandHandlerAdapter<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ValidationDecorator<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<LoginCommand, LoginResult>>());
    }

    /// <summary>
    /// Проверяет, что GetCurrentUser без HTTP-контекста получает Unauthenticated на уровне авторизации без обращения к БД.
    /// </summary>
    /// <returns>Задача проверки запроса профиля.</returns>
    [Fact]
    public async Task AddIdentityModule_GetCurrentUserPipeline_WithoutHttpContext_ReturnsUnauthenticatedWithoutDatabase()
    {
        // Реальный CurrentUser не обращается к БД, если HttpContext отсутствует.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        using IServiceScope scope = provider.CreateScope();

        // Резолвим единый конвейер запроса с внешним Result<GetCurrentUserResult, PipelineError>.
        IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>();
        Result<GetCurrentUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Без подтверждённой личности AuthorizationDecorator возвращает Unauthenticated до обработчика и БД.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Null(scope.ServiceProvider.GetService<IPipeline<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<
            IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, ValidationFailed>>>());
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<GetCurrentUserQueryHandler>());
        Assert.Null(scope.ServiceProvider.GetService<QueryHandlerAdapter<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<AuthorizationDecorator<GetCurrentUserQuery, GetCurrentUserResult>>());
    }

    /// <summary>
    /// Проверяет scoped, singleton и корректное разделение lifetime всех зарегистрированных сервисов.
    /// </summary>
    /// <returns>Задача проверки времени жизни зависимостей.</returns>
    [Fact]
    public async Task AddIdentityModule_RegistersPipelinesAndServicesWithCorrectLifetimes()
    {
        // Создаём два независимых scope, имитирующих два запроса.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        await using AsyncServiceScope firstScope = provider.CreateAsyncScope();
        await using AsyncServiceScope secondScope = provider.CreateAsyncScope();
        IServiceProvider first = firstScope.ServiceProvider;
        IServiceProvider second = secondScope.ServiceProvider;

        // В одном scope конвейер и валидатор — те же экземпляры, а в другом — новые.
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> firstPipeline =
            first.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> repeatedFirstPipeline =
            first.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> secondPipeline =
            second.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();
        IValidator<SetupCommand> firstValidator = Assert.Single(
            first.GetServices<IValidator<SetupCommand>>());
        IValidator<SetupCommand> repeatedFirstValidator = Assert.Single(
            first.GetServices<IValidator<SetupCommand>>());
        IValidator<SetupCommand> secondValidator = Assert.Single(
            second.GetServices<IValidator<SetupCommand>>());

        Assert.Same(firstPipeline, repeatedFirstPipeline);
        Assert.NotSame(firstPipeline, secondPipeline);
        Assert.Same(firstValidator, repeatedFirstValidator);
        Assert.NotSame(firstValidator, secondValidator);

        // Все scoped-порты и адаптеры различаются между запросами и совпадают при повторном разрешении.
        AssertScoped<IInitialSetupService>(
            first,
            second);
        AssertScoped<IUserRegistrationService>(
            first,
            second);
        AssertScoped<IUserRepository>(
            first,
            second);
        AssertScoped<IUserProfileReader>(
            first,
            second);
        AssertScoped<ISessionRepository>(
            first,
            second);
        AssertScoped<IIdentityUnitOfWork>(
            first,
            second);
        AssertScoped<ISessionIssuer>(
            first,
            second);
        AssertScoped<ISessionValidator>(
            first,
            second);
        AssertScoped<IPasswordVerifier>(
            first,
            second);
        AssertScoped<ICurrentUser>(
            first,
            second);
        AssertScoped<IPermissionChecker>(
            first,
            second);
        AssertScoped<IPasswordHasher<User>>(
            first,
            second);
        AssertScoped<IdentityDbContext>(
            first,
            second);
        AssertScoped<UserManager<User>>(
            first,
            second);

        // Singleton-сервисы общие для обоих scope; IHttpContextAccessor стандартно singleton.
        AssertSameSingleton<ISessionTokenService>(
            first,
            second);
        AssertSameSingleton<TimeProvider>(
            first,
            second);
        AssertSameSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(
            first,
            second);

        Assert.Same(TimeProvider.System, first.GetRequiredService<TimeProvider>());
    }

    /// <summary>
    /// Проверяет, что фабрика создаёт отдельные контексты без нарушения scoped-регистрации.
    /// </summary>
    [Fact]
    public async Task AddIdentityModule_ContextFactory_CreatesIndependentContexts()
    {
        // Контейнер проверяется строго, без фактического подключения к PostgreSQL.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider(CreateProviderOptions());
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        // Обычные репозитории сохраняют общий контекст scope, фабрика выдаёт самостоятельные экземпляры.
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        IDbContextFactory<IdentityDbContext> factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<IdentityDbContext>>();
        await using IdentityDbContext firstDbContext = await factory.CreateDbContextAsync();
        await using IdentityDbContext secondDbContext = await factory.CreateDbContextAsync();

        Assert.Same(dbContext, scope.ServiceProvider.GetRequiredService<IdentityDbContext>());
        Assert.NotSame(dbContext, firstDbContext);
        Assert.NotSame(firstDbContext, secondDbContext);
        Assert.Equal(
            dbContext.Database.GetConnectionString(),
            firstDbContext.Database.GetConnectionString());
    }

    /// <summary>
    /// Проверяет, что реальная регистрация модуля без подмен проходит ValidateOnBuild и ValidateScopes и разрешает все конвейеры.
    /// </summary>
    /// <returns>Задача строгой проверки контейнера.</returns>
    [Fact]
    public async Task AddIdentityModule_WithoutSubstitutions_PassesValidateOnBuildAndValidateScopes()
    {
        // Строгий контейнер проверяет отсутствие captive dependencies и разрешимость всех keyed-обработчиков.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule(UnusedConnectionString);
        var strictOptions = new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true };
        await using ServiceProvider provider = services.BuildServiceProvider(strictOptions);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        // Все пять публичных конвейеров разрешаются из строгого контейнера с единым внешним PipelineError.
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<LoginCommand, Result<LoginResult, PipelineError>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<
            IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>());

        // Внутренние обработчики и адаптеры остаются скрытыми от обычного разрешения.
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<SetupCommand, SetupResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<RegisterCommand, RegisterResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<CreateUserCommand, CreateUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<ICommandHandler<LoginCommand, LoginResult>>());
        Assert.Null(scope.ServiceProvider.GetService<IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>>());
        Assert.Null(scope.ServiceProvider.GetService<LoginCommandHandler>());
        Assert.Null(scope.ServiceProvider.GetService<CreateUserCommandHandler>());
    }

    /// <summary>
    /// Проверяет, что тест может заменить прикладные порты управляемыми реализациями и провести вход через реальный конвейер.
    /// </summary>
    /// <returns>Задача проверки тестовой подмены портов.</returns>
    [Fact]
    public async Task AddIdentityModule_WithSubstitutedPorts_UsesTestDoublesInRealLoginPipeline()
    {
        // Заменяем только нужные порты после регистрации модуля: последняя регистрация побеждает.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule(UnusedConnectionString);
        var currentUser = new FakeCurrentUser();
        var fixedExpiresAtUtc = new DateTimeOffset(
            2026,
            12,
            27,
            0,
            0,
            0,
            TimeSpan.Zero);
        User user = Assert.IsType<User>(User.Create(
            "member@example.test",
            "member",
            "Анна",
            "Тестова",
            patronymic: null,
            new DateTimeOffset(
                2026,
                12,
                26,
                12,
                0,
                0,
                TimeSpan.Zero)).Value);
        user.EmailConfirmed = true;
        var users = new FakeUserRepository { FoundUser = user, RoleNames = [nameof(UserRole.User)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer
        {
            Result = new SessionIssueResult.Issued(
                "substituted-token",
                fixedExpiresAtUtc)
        };
        services.AddSingleton<ICurrentUser>(currentUser);
        services.AddSingleton<IUserRepository>(users);
        services.AddSingleton<IPasswordVerifier>(passwords);
        services.AddSingleton<ISessionIssuer>(sessions);
        await using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        // Без HTTP-контекста используется подменённый ICurrentUser.
        Assert.Same(currentUser, scope.ServiceProvider.GetRequiredService<ICurrentUser>());
        Assert.Null(scope.ServiceProvider.GetRequiredService<ICurrentUser>().UserId);

        // Реальный анонимный конвейер входа вызывает подменённые порты и возвращает выданный ими токен.
        IPipeline<LoginCommand, Result<LoginResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<LoginCommand, Result<LoginResult, PipelineError>>>();
        Result<LoginResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new LoginCommand(
                "member@example.test",
                "correct-horse-battery"),
            CancellationToken.None);
        LoginResult business = Assert.IsType<LoginResult>(outer.Value);
        LoginResult.Authenticated authenticated = Assert.IsType<LoginResult.Authenticated>(business.Value);

        Assert.Equal("substituted-token", authenticated.SessionToken);
        Assert.Equal(fixedExpiresAtUtc, authenticated.ExpiresAtUtc);
        Assert.Equal(1, users.FindByEmailCallCount);
        Assert.Equal(1, passwords.CallCount);
        Assert.Equal(1, sessions.CallCount);
        Assert.Same(user, sessions.RequestedUser);
    }

    /// <summary>
    /// Проверяет, что scoped-сервис создаётся заново в другом scope и переиспользуется в одном.
    /// </summary>
    /// <typeparam name="TService">Проверяемый сервис контейнера.</typeparam>
    /// <param name="first">Первый scope.</param>
    /// <param name="second">Второй scope.</param>
    private static void AssertScoped<TService>(
        IServiceProvider first,
        IServiceProvider second)
        where TService : class
    {
        // Повторное разрешение в одном scope возвращает тот же экземпляр, в другом — новый.
        TService firstInstance = first.GetRequiredService<TService>();

        Assert.Same(firstInstance, first.GetRequiredService<TService>());
        Assert.NotSame(firstInstance, second.GetRequiredService<TService>());
    }

    /// <summary>
    /// Проверяет, что singleton-сервис один и тот же в обоих scope.
    /// </summary>
    /// <typeparam name="TService">Проверяемый сервис контейнера.</typeparam>
    /// <param name="first">Первый scope.</param>
    /// <param name="second">Второй scope.</param>
    private static void AssertSameSingleton<TService>(
        IServiceProvider first,
        IServiceProvider second)
        where TService : class
    {
        // Singleton не должен зависеть от области запроса и создаётся один раз на провайдер.
        TService firstInstance = first.GetRequiredService<TService>();

        Assert.Same(firstInstance, first.GetRequiredService<TService>());
        Assert.Same(firstInstance, second.GetRequiredService<TService>());
    }

    /// <summary>
    /// Создаёт параметры проверки scope-зависимостей контейнера.
    /// </summary>
    /// <returns>Параметры с включённой проверкой scopes.</returns>
    private static ServiceProviderOptions CreateProviderOptions()
    {
        // ValidateOnBuild проверяется отдельным тестом; здесь достаточно контролировать scopes.
        return new ServiceProviderOptions { ValidateScopes = true };
    }
}

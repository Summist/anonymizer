using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.DependencyInjection;
using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Application.Features.ConfirmEmail;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.GetMySessions;
using Anonymizer.Identity.Application.Features.GetUserSessions;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Logout;
using Anonymizer.Identity.Application.Features.LogoutAll;
using Anonymizer.Identity.Application.Features.LogoutOtherSessions;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.RequestEmailConfirmation;
using Anonymizer.Identity.Application.Features.RequestPasswordReset;
using Anonymizer.Identity.Application.Features.ResetPassword;
using Anonymizer.Identity.Application.Features.RevokeSession;
using Anonymizer.Identity.Application.Features.RevokeUserSession;
using Anonymizer.Identity.Application.Features.RevokeUserSessions;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Contracts.Authentication;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Domain.Users.Rules;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Authorization;
using Anonymizer.Identity.Infrastructure.Outbox;
using Anonymizer.Identity.Infrastructure.Passwords;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Identity.Infrastructure.Persistence.Repositories;
using Anonymizer.Identity.Infrastructure.Registration;
using Anonymizer.Identity.Infrastructure.Sessions;
using Anonymizer.Identity.Infrastructure.Setup;
using Anonymizer.Identity.Infrastructure.Users;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Identity.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует EF Core, ASP.NET Core Identity и реализации портов Identity в DI-контейнере.
/// </summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Подключает проверку серверной сессии как основную схему аутентификации HTTP-запросов.
    /// </summary>
    /// <param name="services">Службы веб-приложения.</param>
    /// <returns>Исходная коллекция служб.</returns>
    /// <exception cref="ArgumentNullException">Коллекция служб не задана.</exception>
    public static IServiceCollection AddIdentityAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Схему подключает только веб-приложение. Фоновые службы используют модуль без неё.
        services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
                SessionAuthenticationHandler.SchemeName,
                configureOptions: null);

        return services;
    }

    /// <summary>
    /// Добавляет инфраструктуру Identity: контекст PostgreSQL, <c>UserManager</c>, роли и сервисы модуля.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="connectionString">Строка подключения к PostgreSQL, полученная из конфигурации хоста.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="connectionString"/> равен <see langword="null"/>, пустой строке или состоит из пробелов.
    /// </exception>
    /// <exception cref="InvalidOperationException">Имя или тип события Identity уже заняты другой регистрацией.</exception>
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        string connectionString)
    {
        // Проверяем входные зависимости до регистрации, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Регистрируем контракты модуля до подключения его хранилища.
        services.AddIdentityIntegrationEvents();

        // Фабрика создаёт независимые контексты операций, а обычный контекст остаётся scoped для Identity и репозиториев.
        services.AddDbContextFactory<IdentityDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "identity")));

        // Службы учётных записей не зависят от схемы аутентификации веб-приложения.
        services.AddIdentityCore<User>(options =>
            {
                // Политика создания паролей использует единые границы PasswordPolicy и не требует special-символов.
                options.Password.RequiredLength = PasswordPolicy.MinLength;
                options.Password.RequiredUniqueChars = 1;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // Username подчиняется доменному набору символов, а не формату email в качестве логина.
                options.User.AllowedUserNameCharacters = UsernameRules.AllowedCharacters;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<IdentityDbContext>();

        // Источник времени — singleton, если хост или тест уже не зарегистрировал собственный.
        services.TryAddSingleton(TimeProvider.System);

        // Стандартный доступ к HttpContext нужен только адаптеру CurrentUser во внешнем слое.
        services.AddHttpContextAccessor();

        // Регистрируем реализации портов Application: первичную настройку и атомарную регистрацию пользователей.
        services.AddScoped<UserAccountCreator>();
        services.AddScoped<IInitialSetupService, InitialSetupService>();
        services.AddScoped<IUserRegistrationService, UserRegistrationService>();

        // Чтение учётной записи и профиля выполняют репозитории без отслеживания.
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IUserProfileReader, UserProfileReader>();
        services.AddScoped<IUserEmailRecipientReader, UserEmailRecipientReader>();

        // Команды изменения сессий используют один контекст и явную единицу работы.
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<IIdentityUnitOfWork, IdentityUnitOfWork>();

        // Издатель привязан к модулю; сериализатор с реестром событий предоставляет хост.
        services.AddKeyedScoped<IIntegrationEventPublisher>(
            "identity",
            (
                provider,
                _) =>
                new IdentityIntegrationEventPublisher(
                    provider.GetRequiredService<IdentityDbContext>(),
                    provider.GetRequiredService<IIntegrationEventSerializer>()));
        services.AddScoped<IdentityOutboxStore>();
        services.AddKeyedScoped<IOutboxStore>(
            "identity",
            (
                provider,
                _) =>
                provider.GetRequiredService<IdentityOutboxStore>());

        // Сервис токенов не зависит от области запроса и регистрируется singleton; выпуск и проверка сессий scoped.
        services.AddSingleton<ISessionTokenService, SessionTokenService>();
        services.AddScoped<ISessionIssuer, SessionIssuer>();
        services.AddScoped<ISessionValidator, SessionValidator>();

        // Проверка пароля scoped, потому что IPasswordHasher<User> регистрируется Identity как scoped.
        // Общий кеш хранит только фиктивного пользователя и его хеш, без зависимостей запроса.
        services.AddSingleton<DummyPasswordHashCache>();
        services.AddScoped<IPasswordVerifier, PasswordVerifier>();
        services.AddScoped<IChangePasswordService, ChangePasswordService>();

        // CurrentUser читает только доверенные claims HttpContext и не обращается к базе.
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<ICurrentIdentitySession, CurrentIdentitySession>();

        // Проверка разрешений scoped: читает только ICurrentUser и неизменяемую карту ролей, без БД и кеша.
        services.AddScoped<IPermissionChecker, PermissionChecker>();

        // Первичная настройка и создание пользователей проходят через общую валидацию.
        services.AddValidatedCommandPipeline<
            SetupCommand,
            SetupResult,
            SetupCommandHandler,
            SetupCommandValidator>();

        services.AddValidatedCommandPipeline<
            RegisterCommand,
            RegisterResult,
            RegisterCommandHandler,
            RegisterCommandValidator>();

        services.AddValidatedCommandPipeline<
            CreateUserCommand,
            CreateUserResult,
            CreateUserCommandHandler,
            CreateUserCommandValidator>();

        // Запрос профиля не имеет входных полей, а вход требует валидации.
        services.AddValidatedCommandPipeline<
            LoginCommand,
            LoginResult,
            LoginCommandHandler,
            LoginCommandValidator>();

        services.AddValidatedCommandPipeline<
            ChangePasswordCommand,
            Result<Unit, OperationError>,
            ChangePasswordCommandHandler,
            ChangePasswordCommandValidator>();

        services.AddQueryPipeline<
            GetCurrentUserQuery,
            GetCurrentUserResult,
            GetCurrentUserQueryHandler>();

        // Обе группы операций используют одинаковую проверку владельца и актуальной сессии.
        services.AddScoped<ISessionReader, SessionReader>();
        services.AddScoped<ISessionRevocationService, SessionRevocationService>();

        services.AddCommandPipeline<
            LogoutCommand,
            Result<Unit, OperationError>,
            LogoutCommandHandler>();

        services.AddCommandPipeline<
            LogoutAllCommand,
            Result<Unit, OperationError>,
            LogoutAllCommandHandler>();

        services.AddCommandPipeline<
            LogoutOtherSessionsCommand,
            Result<Unit, OperationError>,
            LogoutOtherSessionsCommandHandler>();

        services.AddValidatedCommandPipeline<
            RevokeSessionCommand,
            Result<Unit, OperationError>,
            RevokeSessionCommandHandler,
            RevokeSessionCommandValidator>();

        services.AddValidatedCommandPipeline<
            RevokeUserSessionCommand,
            Result<Unit, OperationError>,
            RevokeUserSessionCommandHandler,
            RevokeUserSessionCommandValidator>();

        services.AddValidatedCommandPipeline<
            RevokeUserSessionsCommand,
            Result<Unit, OperationError>,
            RevokeUserSessionsCommandHandler,
            RevokeUserSessionsCommandValidator>();

        services.AddQueryPipeline<
            GetMySessionsQuery,
            Result<IReadOnlyList<SessionDto>, OperationError>,
            GetMySessionsQueryHandler>();

        services.AddValidatedQueryPipeline<
            GetUserSessionsQuery,
            Result<IReadOnlyList<SessionDto>, OperationError>,
            GetUserSessionsQueryHandler,
            GetUserSessionsQueryValidator>();

        // Возвращаем коллекцию для цепочки дальнейших регистраций в хосте.
        return services;
    }

    /// <summary>
    /// Подключает команды и защиту одноразовых ссылок для хоста с почтовой доставкой.
    /// </summary>
    /// <param name="services">Службы приложения с зарегистрированным модулем учётных записей.</param>
    /// <returns>Исходная коллекция служб.</returns>
    public static IServiceCollection AddIdentityEmailActions(this IServiceCollection services)
    {
        // Секрет ссылки выдаётся только при подготовке письма.
        services.AddDataProtection();
        services.AddScoped<EmailActionService>();
        services.AddScoped<EmailConfirmationService>();
        services.AddScoped<IEmailConfirmationService>(provider => provider.GetRequiredService<EmailConfirmationService>());
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IEmailActionService>(provider => provider.GetRequiredService<EmailActionService>());

        services.AddValidatedCommandPipeline<
            RequestEmailConfirmationCommand,
            Result<Unit, OperationError>,
            RequestEmailConfirmationCommandHandler,
            RequestEmailConfirmationCommandValidator>();

        services.AddValidatedCommandPipeline<
            ConfirmEmailCommand,
            Result<Unit, OperationError>,
            ConfirmEmailCommandHandler,
            ConfirmEmailCommandValidator>();

        services.AddValidatedCommandPipeline<
            RequestPasswordResetCommand,
            Result<Unit, OperationError>,
            RequestPasswordResetCommandHandler,
            RequestPasswordResetCommandValidator>();

        services.AddValidatedCommandPipeline<
            ResetPasswordCommand,
            Result<Unit, OperationError>,
            ResetPasswordCommandHandler,
            ResetPasswordCommandValidator>();

        return services;
    }

    /// <summary>
    /// Подключает отдельный фоновый воркер исходящей очереди Identity в запускающем хосте.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="options">Настройки обработки исходящей очереди.</param>
    /// <returns>Коллекция сервисов для продолжения регистрации.</returns>
    /// <remarks>
    /// Хост регистрирует модуль Identity, сериализатор и обработчики событий.
    /// При запуске воркер проверяет хранилище, сериализатор и диспетчер в отдельной области.
    /// Получатели конкретного события разрешаются при его доставке.
    /// </remarks>
    public static IServiceCollection AddIdentityOutboxWorker(
        this IServiceCollection services,
        OutboxOptions options)
    {
        // Запуск фонового процесса является отдельным выбором хоста.
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddScoped<IIntegrationEventDispatcher, IntegrationEventDispatcher>();
        // Привязываем чтение показателей к тому же модулю, что и воркер.
        services.AddKeyedScoped<Func<CancellationToken, Task<(long Count, DateTimeOffset? Oldest)>>>(
            typeof(IdentityOutboxStore),
            (
                provider,
                _) => provider.GetRequiredService<IdentityOutboxStore>().ReadQueueAsync);
        services.AddHostedService<OutboxWorker<IdentityOutboxStore>>(provider =>
            new OutboxWorker<IdentityOutboxStore>(
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<TimeProvider>(),
                options,
                provider.GetRequiredService<ILogger<OutboxWorker<IdentityOutboxStore>>>()));

        return services;
    }
}

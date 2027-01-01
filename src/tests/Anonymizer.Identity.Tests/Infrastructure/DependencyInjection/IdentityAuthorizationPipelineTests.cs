using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Abstractions.Services;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Tests.Application.Fakes;
using Anonymizer.Infrastructure.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет полные конвейеры Identity через реальную регистрацию модуля: атрибуты команд, AuthorizationDecorator,
/// ValidationDecorator, адаптеры и бизнес-обработчики с фейковыми портами и управляемым текущим пользователем.
/// </summary>
/// <remarks>
/// Контейнер собирается с <c>ValidateOnBuild = true</c> и <c>ValidateScopes = true</c> и заведомо недоступной<br/>
/// строкой подключения: ни один успешный или отклонённый сценарий не должен обращаться к PostgreSQL.<br/>
/// Подмены портов и текущего пользователя регистрируются после <c>AddIdentityModule</c> и побеждают last-wins.<br/>
/// Анонимный вызывающий явно моделируется значениями по умолчанию <see cref="FakeCurrentUser"/>.<br/>
/// Аутентифицированный вызывающий всегда получает непустые идентификаторы, известную роль и признак входа.
/// </remarks>
public sealed class IdentityAuthorizationPipelineTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1";

    private const string ValidPassword = "correct-horse-battery";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        27,
        10,
        0,
        0,
        TimeSpan.Zero);
    private static readonly string[] _expectedInvalidCreateUserFields =
        ["email", "firstName", "lastName", "password", "patronymic", "role", "username"];

    /// <summary>
    /// Проверяет, что анонимный Setup с невалидной командой получает PipelineError.ValidationFailed без вызова порта.
    /// </summary>
    /// <returns>Задача проверки валидации анонимного Setup.</returns>
    [Fact]
    public async Task SetupPipeline_InvalidCommand_ReturnsValidationFailedWithoutCallingSetupPort()
    {
        // Анонимный доступ разрешён атрибутом; невалидный ввод должен остановиться на ValidationDecorator.
        var setup = new FakeInitialSetupService();
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IInitialSetupService>(setup);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();

        // Выполняем невалидную команду от имени анонимного пользователя.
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

        // Отказ валидации находится в PipelineError, а порт setup не вызывается.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "email");
        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "password");
        Assert.Equal(0, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что анонимный Setup с валидной командой доходит до порта и возвращает бизнес-снимок администратора.
    /// </summary>
    /// <returns>Задача проверки успешного анонимного Setup.</returns>
    [Fact]
    public async Task SetupPipeline_ValidCommandFromAnonymousCaller_CallsSetupPortAndReturnsUserDto()
    {
        // Порт возвращает доменного администратора; обработчик формирует UserDto.
        var setup = new FakeInitialSetupService { Administrator = CreateDomainUser(
            "owner@example.test",
            "owner") };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IInitialSetupService>(setup);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<SetupCommand, Result<SetupResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<SetupCommand, Result<SetupResult, PipelineError>>>();

        // Анонимная политика пропускает валидную команду к обработчику и порту.
        Result<SetupResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new SetupCommand(
                "owner@example.test",
                "owner",
                ValidPassword,
                "Иван",
                "Иванов",
                setupSecret: new string(
                    'A',
                    64),
                patronymic: "Иванович"),
            CancellationToken.None);

        // Внешний успех содержит бизнес-результат SetupResult с UserDto администратора.
        SetupResult business = Assert.IsType<SetupResult>(outer.Value);
        UserDto dto = Assert.IsType<UserDto>(business.Value);

        Assert.Equal("owner@example.test", dto.Email);
        Assert.Equal("owner", dto.Username);
        Assert.Equal(UserRole.Admin, dto.Role);
        Assert.Equal(1, setup.CallCount);
        Assert.Equal("owner@example.test", setup.RequestedEmail);
    }

    /// <summary>
    /// Проверяет, что анонимная Register с невалидной командой получает ValidationFailed без вызова порта регистрации.
    /// </summary>
    /// <returns>Задача проверки валидации анонимной регистрации.</returns>
    [Fact]
    public async Task RegisterPipeline_InvalidCommand_ReturnsValidationFailedWithoutCallingRegistrationPort()
    {
        // Анонимный доступ разрешён; незаполненная команда должна остановиться до порта регистрации.
        var registration = new FakeUserRegistrationService();
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>>();

        // Пустые поля дают ошибки валидации, а не бизнес-отказ регистрации.
        Result<RegisterResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new RegisterCommand(
                null,
                null,
                null,
                null,
                null),
            CancellationToken.None);

        // Проверяем PipelineError.ValidationFailed и отсутствие вызовов обоих методов порта.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "email");
        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "username");
        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "password");
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
    }

    /// <summary>
    /// Проверяет, что анонимная Register с валидной командой вызывает порт и возвращает UserDto с ролью User.
    /// </summary>
    /// <returns>Задача проверки успешной анонимной регистрации.</returns>
    [Fact]
    public async Task RegisterPipeline_ValidCommandFromAnonymousCaller_CallsRegistrationPortAndReturnsUserDto()
    {
        // Порт возвращает созданного пользователя; обработчик назначает бизнес-роль User.
        var registration = new FakeUserRegistrationService
        {
            RegistrationOutcome = CreateDomainUser(
                "member@example.test",
                "member",
                "Анна",
                "Тестова")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>>();

        // Валидная команда проходит анонимную политику, валидатор и адаптер до порта.
        Result<RegisterResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new RegisterCommand(
                "member@example.test",
                "member",
                ValidPassword,
                "Анна",
                "Тестова"),
            CancellationToken.None);

        // Внешний успех содержит RegisterResult с UserDto роли User.
        RegisterResult business = Assert.IsType<RegisterResult>(outer.Value);
        UserDto dto = Assert.IsType<UserDto>(business.Value);

        Assert.Equal("member@example.test", dto.Email);
        Assert.Equal("member", dto.Username);
        Assert.Equal(UserRole.User, dto.Role);
        Assert.Equal(1, registration.RegisterCallCount);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.NotNull(registration.RequestedRegisterAccount);
    }

    /// <summary>
    /// Проверяет, что анонимный Login с невалидной командой получает ValidationFailed без обращения к портам входа.
    /// </summary>
    /// <returns>Задача проверки валидации анонимного входа.</returns>
    [Fact]
    public async Task LoginPipeline_InvalidCommand_ReturnsValidationFailedWithoutCallingLoginPorts()
    {
        // Все порты входа — управляемые фейки; невалидный ввод не должен их касаться.
        var users = new FakeUserRepository();
        var passwords = new FakePasswordVerifier();
        var sessions = new FakeSessionIssuer();
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserRepository>(users);
            services.AddSingleton<IPasswordVerifier>(passwords);
            services.AddSingleton<ISessionIssuer>(sessions);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<LoginCommand, Result<LoginResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<LoginCommand, Result<LoginResult, PipelineError>>>();

        // Некорректный email и пустой пароль останавливаются валидатором.
        Result<LoginResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new LoginCommand(
                "not-an-email",
                ""),
            CancellationToken.None);

        // Ошибки находятся в PipelineError.ValidationFailed, счётчики портов равны нулю.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "email");
        Assert.Contains(
            failed.Errors,
            fieldError => fieldError.Field == "password");
        Assert.Equal(0, users.FindByEmailCallCount);
        Assert.Equal(0, passwords.CallCount);
        Assert.Equal(0, sessions.CallCount);
    }

    /// <summary>
    /// Проверяет, что анонимный Login с валидными данными вызывает порты входа и возвращает Authenticated в успехе.
    /// </summary>
    /// <returns>Задача проверки успешного анонимного входа.</returns>
    [Fact]
    public async Task LoginPipeline_ValidCommandFromAnonymousCaller_CallsLoginPortsAndReturnsAuthenticated()
    {
        // Готовим существующего администратора с известной ролью и успешные ответы всех трёх портов входа.
        User admin = CreateDomainUser(
            "admin@example.test",
            "admin");
        var users = new FakeUserRepository { FoundUser = admin, RoleNames = [nameof(UserRole.Admin)] };
        var passwords = new FakePasswordVerifier { VerifyResult = true };
        var sessions = new FakeSessionIssuer
        {
            Result = new SessionIssueResult.Issued(
                "pipeline-session-token",
                _now.AddHours(12))
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserRepository>(users);
            services.AddSingleton<IPasswordVerifier>(passwords);
            services.AddSingleton<ISessionIssuer>(sessions);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<LoginCommand, Result<LoginResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<LoginCommand, Result<LoginResult, PipelineError>>>();

        // Анонимная политика пропускает валидный вход; обработчик вызывает порты и возвращает токен.
        Result<LoginResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new LoginCommand(
                "admin@example.test",
                ValidPassword),
            CancellationToken.None);

        // Внешний успех содержит LoginResult.Authenticated с безопасным DTO и выданным токеном.
        LoginResult business = Assert.IsType<LoginResult>(outer.Value);
        LoginResult.Authenticated authenticated = Assert.IsType<LoginResult.Authenticated>(business.Value);

        Assert.Equal("admin@example.test", authenticated.User.Email);
        Assert.Equal("pipeline-session-token", authenticated.SessionToken);
        Assert.Equal(_now.AddHours(12), authenticated.ExpiresAtUtc);
        Assert.Equal(1, users.FindByEmailCallCount);
        Assert.Equal(1, passwords.CallCount);
        Assert.Equal(1, sessions.CallCount);
        Assert.Same(admin, sessions.RequestedUser);
    }

    /// <summary>
    /// Проверяет, что анонимный GetCurrentUser отклоняется авторизацией с Unauthenticated без чтения профиля.
    /// </summary>
    /// <returns>Задача проверки отказа анонимного запроса профиля.</returns>
    [Fact]
    public async Task GetCurrentUserPipeline_AnonymousCaller_ReturnsUnauthenticatedWithoutReadingProfile()
    {
        // Читатель профиля настроен на успешный ответ, но при отказе авторизации не должен вызываться.
        var reader = new FakeUserProfileReader { Profile = CreateProfile(
            Guid.NewGuid(),
            nameof(UserRole.User)) };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserProfileReader>(reader);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>();

        // RequireAuthentication с анонимным production-checker даёт PipelineError.Unauthenticated.
        Result<GetCurrentUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Проверяем отказ авторизации и отсутствие обращения к read-порту.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Equal(0, reader.CallCount);
        Assert.Null(reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что неполный контекст (без роли) не проходит RequireAuthentication и не читает профиль.
    /// </summary>
    /// <returns>Задача проверки отказа неполного контекста.</returns>
    [Fact]
    public async Task GetCurrentUserPipeline_IncompleteCaller_ReturnsUnauthenticatedWithoutReadingProfile()
    {
        // Идентификаторы и флаг заданы, но роль отсутствует, поэтому production-checker не подтверждает личность.
        var incompleteCaller = new FakeCurrentUser
        {
            UserId = Guid.NewGuid(),
            SessionId = Guid.NewGuid(),
            Role = null,
            IsAuthenticated = true
        };
        var reader = new FakeUserProfileReader { Profile = CreateProfile(
            incompleteCaller.UserId.Value,
            nameof(UserRole.User)) };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(incompleteCaller);
            services.AddSingleton<IUserProfileReader>(reader);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>();

        // Неполный контекст отклоняется до бизнес-обработчика и read-порта.
        Result<GetCurrentUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Проверяем Unauthenticated и отсутствие чтения профиля.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Equal(0, reader.CallCount);
    }

    /// <summary>
    /// Проверяет, что полный контекст User или Admin проходит RequireAuthentication и получает бизнес-профиль.
    /// </summary>
    /// <param name="role">Системная роль аутентифицированного вызывающего.</param>
    /// <param name="roleName">Каноническое имя роли для read-модели профиля.</param>
    /// <returns>Задача проверки успешного запроса профиля.</returns>
    [Theory]
    [InlineData(UserRole.User, nameof(UserRole.User))]
    [InlineData(UserRole.Admin, nameof(UserRole.Admin))]
    public async Task GetCurrentUserPipeline_AuthenticatedCaller_ReturnsBusinessProfileAndReadsOnce(
        UserRole role,
        string roleName)
    {
        // Полный доверенный контекст с известной ролью и соответствующий профиль в фейковом read-порте.
        FakeCurrentUser caller = CreateAuthenticatedCaller(role);
        var reader = new FakeUserProfileReader { Profile = CreateProfile(
            caller.UserId!.Value,
            roleName) };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(caller);
            services.AddSingleton<IUserProfileReader>(reader);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>();

        // RequireAuthentication достаточно для ролей User и Admin: профиль читается ровно один раз.
        Result<GetCurrentUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new GetCurrentUserQuery(),
            CancellationToken.None);

        // Внешний успех содержит бизнес-результат с DTO владельца текущей личности.
        GetCurrentUserResult business = Assert.IsType<GetCurrentUserResult>(outer.Value);
        UserDto dto = Assert.IsType<UserDto>(business.Value);

        Assert.Equal(caller.UserId, dto.Id);
        Assert.Equal("member@example.test", dto.Email);
        Assert.Equal(role, dto.Role);
        Assert.Equal(1, reader.CallCount);
        Assert.Equal(caller.UserId, reader.RequestedUserId);
    }

    /// <summary>
    /// Проверяет, что анонимный CreateUser отклоняется с Unauthenticated до валидации, обработчика и порта.
    /// </summary>
    /// <returns>Задача проверки отказа анонимного создания пользователя.</returns>
    [Fact]
    public async Task CreateUserPipeline_AnonymousCaller_ReturnsUnauthenticatedBeforeValidationAndHandler()
    {
        // Настраиваем успешный порт и намеренно невалидную команду: авторизация должна сработать раньше валидации.
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newmember@example.test",
                "newmember",
                "Анна",
                "Тестова")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAnonymousCaller());
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Анонимный вызывающий не допускается даже до ошибок полей команды.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "invalid",
                "a b",
                "short",
                "Анна2",
                " ",
                (UserRole)99,
                "2"),
            CancellationToken.None);

        // Возвращается PipelineError.Unauthenticated; порт записи не вызывается.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Unauthenticated>(error.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что аутентифицированный User без права Users.Create получает Forbidden до валидации и обработчика.
    /// </summary>
    /// <returns>Задача проверки отказа обычному пользователю.</returns>
    [Fact]
    public async Task CreateUserPipeline_UserCaller_ReturnsForbiddenBeforeValidationAndHandler()
    {
        // Полный контекст роли User проходит аутентификацию, но не имеет системных разрешений.
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newmember@example.test",
                "newmember",
                "Анна",
                "Тестова")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAuthenticatedCaller(UserRole.User));
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Намеренно невалидная команда: Forbidden должен прийти раньше ValidationFailed и вызова обработчика.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "invalid",
                "a b",
                "short",
                "Анна2",
                " ",
                (UserRole)99,
                "2"),
            CancellationToken.None);

        // Возвращается PipelineError.Forbidden; порт записи не вызывается.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Forbidden>(error.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что авторизованный Admin с невалидной командой получает ValidationFailed без вызова обработчика и порта.
    /// </summary>
    /// <returns>Задача проверки валидации после успешной авторизации.</returns>
    [Fact]
    public async Task CreateUserPipeline_AdminCallerWithInvalidCommand_ReturnsValidationFailedWithoutCallingPort()
    {
        // Production-checker видит полного администратора и пропускает его к ValidationDecorator.
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newmember@example.test",
                "newmember",
                "Анна",
                "Тестова")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAuthenticatedCaller(UserRole.Admin));
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Невалидные поля и неизвестная роль дают PipelineError.ValidationFailed.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "invalid",
                "a b",
                "short",
                "Анна2",
                " ",
                (UserRole)99,
                "2"),
            CancellationToken.None);

        // Проверяем полный набор ошибочных полей и отсутствие вызовов порта регистрации.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Equal(
            _expectedInvalidCreateUserFields,
            failed.Errors.Select(fieldError => fieldError.Field).Order(StringComparer.Ordinal));
        Assert.All(
            failed.Errors,
            fieldError => Assert.False(string.IsNullOrWhiteSpace(fieldError.Message)));
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
    }

    /// <summary>
    /// Проверяет, что Admin с валидной командой проходит весь конвейер и создаёт пользователя с запрошенной ролью.
    /// </summary>
    /// <param name="role">Запрошенная роль создаваемого пользователя.</param>
    /// <returns>Задача проверки успешного административного создания.</returns>
    [Theory]
    [InlineData(UserRole.User)]
    [InlineData(UserRole.Admin)]
    public async Task CreateUserPipeline_AdminCallerWithValidCommand_CallsHandlerAndRegistrationPort(UserRole role)
    {
        // Production-checker даёт Admin все известные разрешения, включая Users.Create и Users.CreateAdmin.
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newmember@example.test",
                "newmember",
                "Анна",
                "Тестова")
        };
        FakeCurrentUser caller = CreateAuthenticatedCaller(UserRole.Admin);
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(caller);
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Авторизация, валидация, адаптер и обработчик пропускают команду; handler сам проверяет CreateAdmin.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "newmember@example.test",
                "newmember",
                ValidPassword,
                "Анна",
                "Тестова",
                role),
            CancellationToken.None);

        // Внешний успех содержит UserDto созданного пользователя с запрошенной ролью.
        CreateUserResult business = Assert.IsType<CreateUserResult>(outer.Value);
        UserDto dto = Assert.IsType<UserDto>(business.Value);

        Assert.Equal("newmember@example.test", dto.Email);
        Assert.Equal("newmember", dto.Username);
        Assert.Equal(role, dto.Role);
        Assert.Equal(1, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(caller.UserId, registration.RequestedAdministratorId);
        Assert.Equal(role, registration.RequestedCreateRole);
    }

    /// <summary>
    /// Проверяет, что Admin с Users.Create, но без Users.CreateAdmin получает бизнес-Forbidden без вызова порта.
    /// </summary>
    /// <returns>Задача проверки разграничения права на создание администратора в полном конвейере.</returns>
    [Fact]
    public async Task CreateUserPipeline_AdminCallerWithOnlyCreatePermission_ReturnsBusinessForbiddenWithoutCallingPort()
    {
        // Декоратор проверяет общее Users.Create, а обработчик — дополнительное Users.CreateAdmin.
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.Create);
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newadmin@example.test",
                "newadmin",
                "Иван",
                "Админов")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAuthenticatedCaller(UserRole.Admin));
            services.AddSingleton<IPermissionChecker>(permissionChecker);
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Запрос роли Admin проходит декоратор, но handler возвращает бизнес-вариант Forbidden.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "newadmin@example.test",
                "newadmin",
                ValidPassword,
                "Иван",
                "Админов",
                UserRole.Admin),
            CancellationToken.None);

        // Внешний результат успешен: бизнес-отказ Forbidden находится внутри CreateUserResult, а не в PipelineError.
        CreateUserResult business = Assert.IsType<CreateUserResult>(outer.Value);

        Assert.IsType<CreateUserResult.Forbidden>(business.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(2, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.CreateAdmin, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Проверяет, что Admin с одним только Users.CreateAdmin не проходит общее разрешение декоратора.
    /// </summary>
    /// <returns>Задача проверки того, что Users.Create проверяет именно AuthorizationDecorator.</returns>
    [Fact]
    public async Task CreateUserPipeline_AdminCallerWithOnlyCreateAdminPermission_ReturnsPipelineForbiddenWithoutCallingPort()
    {
        // Даём только дополнительное разрешение: общего Users.Create для входа в сценарий недостаточно.
        FakePermissionChecker permissionChecker = new FakePermissionChecker { IsAuthenticated = true }
            .Grant(IdentityPermissions.Users.CreateAdmin);
        var registration = new FakeUserRegistrationService
        {
            AdministrativeCreationOutcome = CreateDomainUser(
                "newadmin@example.test",
                "newadmin",
                "Иван",
                "Админов")
        };
        await using ServiceProvider provider = CreateProvider(services =>
        {
            services.AddSingleton<ICurrentUser>(CreateAuthenticatedCaller(UserRole.Admin));
            services.AddSingleton<IPermissionChecker>(permissionChecker);
            services.AddSingleton<IUserRegistrationService>(registration);
        });
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();

        // Decorator запрашивает Users.Create, получает отказ и не доходит до обработчика.
        Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new CreateUserCommand(
                "newadmin@example.test",
                "newadmin",
                ValidPassword,
                "Иван",
                "Админов",
                UserRole.Admin),
            CancellationToken.None);

        // Возвращается PipelineError.Forbidden, порт не вызывается, checker спрошен только про Users.Create.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);

        Assert.IsType<Forbidden>(error.Value);
        Assert.Equal(0, registration.CreateAsAdministratorCallCount);
        Assert.Equal(0, registration.RegisterCallCount);
        Assert.Equal(1, permissionChecker.HasPermissionCallCount);
        Assert.Equal(IdentityPermissions.Users.Create, permissionChecker.RequestedPermission);
    }

    /// <summary>
    /// Собирает строгий контейнер с реальной регистрацией модуля, управляемым временем и подменами теста.
    /// </summary>
    /// <param name="configure">Действие, добавляющее подмены портов, пользователя или checker-а после регистрации модуля.</param>
    /// <returns>Провайдер с ValidateOnBuild и ValidateScopes, готовый создавать области запросов.</returns>
    private static ServiceProvider CreateProvider(Action<IServiceCollection> configure)
    {
        // Строгий контейнер проверяет граф всех конвейеров, включая AuthorizationDecorator и IPermissionChecker.
        var services = new ServiceCollection();
        services.AddIntegrationEvents();
        services.AddIdentityModule(UnusedConnectionString);
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
        configure(services);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>
    /// Создаёт явно анонимного вызывающего без идентификаторов, роли и признака входа.
    /// </summary>
    /// <returns>Фейк с анонимным состоянием по умолчанию.</returns>
    private static FakeCurrentUser CreateAnonymousCaller()
    {
        // Не полагаемся на неявные значения: анонимный контекст моделируется явно.
        return new FakeCurrentUser
        {
            UserId = null,
            SessionId = null,
            Role = null,
            IsAuthenticated = false
        };
    }

    /// <summary>
    /// Создаёт полный доверенный контекст аутентифицированного пользователя с указанной ролью.
    /// </summary>
    /// <param name="role">Системная роль вызывающего.</param>
    /// <returns>Фейк с непустыми идентификаторами, ролью и признаком входа.</returns>
    private static FakeCurrentUser CreateAuthenticatedCaller(UserRole role)
    {
        // Явно задаём полный набор значений; роль Admin никогда не подставляется по умолчанию.
        return new FakeCurrentUser
        {
            UserId = Guid.NewGuid(),
            SessionId = Guid.NewGuid(),
            Role = role,
            IsAuthenticated = true
        };
    }

    /// <summary>
    /// Создаёт корректную доменную учётную запись для исхода фейкового порта.
    /// </summary>
    /// <param name="email">Email учётной записи.</param>
    /// <param name="username">Username учётной записи.</param>
    /// <param name="firstName">Имя; по умолчанию Иван.</param>
    /// <param name="lastName">Фамилия; по умолчанию Иванов.</param>
    /// <param name="patronymic">Отчество или <see langword="null"/>.</param>
    /// <returns>Активная доменная учётная запись.</returns>
    private static User CreateDomainUser(
        string email,
        string username,
        string firstName = "Иван",
        string lastName = "Иванов",
        string? patronymic = "Иванович")
    {
        // Доменная фабрика проверяет профиль; для валидных тестовых данных ожидается User.
        Result<User, OperationError> result = User.Create(
            email,
            username,
            firstName,
            lastName,
            patronymic,
            _now);

        return Assert.IsType<User>(result.Value);
    }

    /// <summary>
    /// Создаёт валидную read-модель профиля для фейкового <see cref="IUserProfileReader"/>.
    /// </summary>
    /// <param name="userId">Идентификатор владельца профиля.</param>
    /// <param name="roleName">Каноническое имя единственной роли.</param>
    /// <returns>Активный профиль с заполненными обязательными полями.</returns>
    private static UserProfile CreateProfile(
        Guid userId,
        string roleName)
    {
        // Профиль валиден для UserProfileMapper: роль, email, username, имя и фамилия заданы.
        return new UserProfile(
            userId,
            "member@example.test",
            "member",
            "Анна",
            "Тестова",
            null,
            true,
            [roleName]);
    }
}

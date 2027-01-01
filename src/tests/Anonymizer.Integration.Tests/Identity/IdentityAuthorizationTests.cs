using System.Security.Claims;

using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет сквозную системную авторизацию Identity на реальных адаптерах и PostgreSQL.
/// </summary>
/// <remarks>
/// Доверенный <see cref="ClaimsPrincipal"/> строится тестом только из успешного результата
/// <see cref="ISessionValidator"/>, как это делает HTTP-обработчик при проверке cookie.
/// Это интеграционная проверка слоёв без HTTP-эндпоинтов, cookie и <c>AuthenticationHandler</c>.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class IdentityAuthorizationTests : IdentityDatabaseTestBase
{
    private const string MemberEmail = "member@example.test";
    private const string MemberUsername = "member";
    private const string MemberPassword = "member-test-password";
    private const string SecondAdminEmail = "second-admin@example.test";
    private const string SecondAdminUsername = "second.admin";
    private const string SecondAdminPassword = "second-admin-password";

    /// <summary>
    /// Создаёт изолированный сценарий с реальной регистрацией модуля Identity.
    /// </summary>
    /// <param name="fixture">Общий экземпляр PostgreSQL.</param>
    public IdentityAuthorizationTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
        // Реальные адаптеры и порты модуля используются без подмен.
    }

    /// <summary>
    /// Проверяет цепочку SessionValidator → доверенные claims → CurrentUser → PermissionChecker → CreateUser.
    /// </summary>
    /// <returns>Задача проверки полного административного сценария.</returns>
    [Fact]
    public async Task RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator()
    {
        // Создаём администратора, входим и получаем проверенный снимок сессии.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            // Проверяем, что реальные адаптеры читают одну доверенную личность и выдают административные права.
            await using (AsyncServiceScope inspectionScope = Services.CreateAsyncScope())
            {
                IServiceProvider services = inspectionScope.ServiceProvider;
                ICurrentUser currentUser = services.GetRequiredService<ICurrentUser>();
                IPermissionChecker checker = services.GetRequiredService<IPermissionChecker>();
                Assert.Equal(
                    owner.Id,
                    currentUser.UserId);
                Assert.Equal(
                    session.SessionId,
                    currentUser.SessionId);
                Assert.Equal(
                    UserRole.Admin,
                    currentUser.Role);
                Assert.True(currentUser.IsAuthenticated);
                Assert.True(checker.IsAuthenticated);
                Assert.True(checker.HasPermission(IdentityPermissions.Users.Create));
                Assert.True(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
            }

            // Создаём второго администратора через реальный конвейер с валидацией и авторизацией.
            await using AsyncServiceScope creationScope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                creationScope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            var command = new CreateUserCommand(
                SecondAdminEmail,
                SecondAdminUsername,
                SecondAdminPassword,
                "Иван",
                "Тестов",
                UserRole.Admin);
            Result<CreateUserResult, PipelineError> outer =
                await pipeline.ExecuteAsync(
                    command,
                    TestToken);

            // Проверяем бизнес-успех и сохранённую роль Admin без автоматической сессии.
            CreateUserResult business = Assert.IsType<CreateUserResult>(outer.Value);
            UserDto created = Assert.IsType<UserDto>(business.Value);
            Assert.Equal(
                SecondAdminEmail,
                created.Email);
            Assert.Equal(
                UserRole.Admin,
                created.Role);
            await AssertStoredCountsAsync(
                users: 2,
                roleAssignments: 2);
        }
        finally
        {
            // Очищаем AsyncLocal тестового HTTP-контекста после сценария.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что самостоятельно зарегистрированный User не может создавать пользователей или администраторов.
    /// </summary>
    /// <returns>Задача проверки отказа до вызова портов записи.</returns>
    [Fact]
    public async Task RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin()
    {
        // После setup регистрируем обычного пользователя анонимной командой и входим под ним.
        await SetupAsync();
        await RegisterMemberAsync();
        LoginResult.Authenticated login = await LoginAsync(
            MemberEmail,
            MemberPassword);
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            // Проверяем роль и отсутствие административных разрешений у реального PermissionChecker.
            await using (AsyncServiceScope inspectionScope = Services.CreateAsyncScope())
            {
                Assert.Equal(
                    UserRole.User,
                    session.Role);
                IPermissionChecker checker =
                    inspectionScope.ServiceProvider.GetRequiredService<IPermissionChecker>();

                Assert.True(checker.IsAuthenticated);
                Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
                Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
            }

            // Обе запрещённые попытки должны завершиться PipelineError.Forbidden без записи.
            PipelineError userRoleError = await CreateUserExpectingPipelineErrorAsync(
                login.User.Id,
                UserRole.User);
            Assert.IsType<Anonymizer.BuildingBlocks.Results.Forbidden>(userRoleError.Value);
            PipelineError adminRoleError = await CreateUserExpectingPipelineErrorAsync(
                login.User.Id,
                UserRole.Admin);
            Assert.IsType<Anonymizer.BuildingBlocks.Results.Forbidden>(adminRoleError.Value);
            await AssertStoredCountsAsync(
                users: 2,
                roleAssignments: 2);
        }
        finally
        {
            // Очищаем контекст после проверки отказа.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что созданный администратор может создавать как обычных пользователей, так и администраторов.
    /// </summary>
    /// <returns>Задача проверки возможностей второго администратора.</returns>
    [Fact]
    public async Task RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin()
    {
        // Первый администратор создаёт второго через реальный конвейер.
        await SetupAsync();
        LoginResult.Authenticated ownerLogin = await LoginAsync();
        ValidatedSession ownerSession = await VerifySessionAsync(ownerLogin.SessionToken);
        UseTrustedSession(ownerSession);

        try
        {
            await using AsyncServiceScope creationScope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                creationScope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            Result<CreateUserResult, PipelineError> createdAdminOuter = await pipeline.ExecuteAsync(
                new CreateUserCommand(
                    SecondAdminEmail,
                    SecondAdminUsername,
                    SecondAdminPassword,
                    "Иван",
                    "Тестов",
                    UserRole.Admin),
                TestToken);

            Assert.Equal(
                UserRole.Admin,
                Assert.IsType<UserDto>(
                    Assert.IsType<CreateUserResult>(createdAdminOuter.Value).Value).Role);

            // Второй администратор входит и получает собственную сессию с актуальной ролью.
            LoginResult.Authenticated secondLogin = await LoginAsync(
                SecondAdminEmail,
                SecondAdminPassword);
            ValidatedSession secondSession = await VerifySessionAsync(secondLogin.SessionToken);
            Assert.Equal(
                UserRole.Admin,
                secondSession.Role);
            UseTrustedSession(secondSession);

            await using (AsyncServiceScope checkerScope = Services.CreateAsyncScope())
            {
                IPermissionChecker checker =
                    checkerScope.ServiceProvider.GetRequiredService<IPermissionChecker>();

                Assert.True(checker.HasPermission(IdentityPermissions.Users.Create));
                Assert.True(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
            }

            // Создаём User и ещё одного Admin; все назначения должны сохраниться.
            await using AsyncServiceScope secondScope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> secondPipeline =
                secondScope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            Result<CreateUserResult, PipelineError> userOuter = await secondPipeline.ExecuteAsync(
                new CreateUserCommand(
                    MemberEmail,
                    MemberUsername,
                    MemberPassword,
                    "Анна",
                    "Тестова",
                    UserRole.User),
                TestToken);

            Assert.Equal(
                UserRole.User,
                Assert.IsType<UserDto>(
                    Assert.IsType<CreateUserResult>(userOuter.Value).Value).Role);

            await using AsyncServiceScope latestScope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> latestPipeline =
                latestScope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            Result<CreateUserResult, PipelineError> adminOuter = await latestPipeline.ExecuteAsync(
                new CreateUserCommand(
                    "third-admin@example.test",
                    "third.admin",
                    "third-admin-password",
                    "Пётр",
                    "Тестов",
                    UserRole.Admin),
                TestToken);

            Assert.IsType<UserDto>(
                Assert.IsType<CreateUserResult>(adminOuter.Value).Value);
            await AssertStoredCountsAsync(
                users: 4,
                roleAssignments: 4);
        }
        finally
        {
            // Очищаем контекст последнего администратора.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что самостоятельная регистрация после setup всегда создаёт только пользователя с ролью User.
    /// </summary>
    /// <returns>Задача проверки результата самостоятельной регистрации.</returns>
    [Fact]
    public async Task Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission()
    {
        // Саморегистрация выполняется анонимно и не содержит роли в команде.
        await SetupAsync();
        UserDto member = await RegisterMemberAsync();

        // Возвращённый профиль и последующий вход отражают только роль User.
        Assert.Equal(
            UserRole.User,
            member.Role);
        LoginResult.Authenticated login = await LoginAsync(
            MemberEmail,
            MemberPassword);
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();
            Assert.Equal(
                UserRole.User,
                session.Role);
            Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
            Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));
        }
        finally
        {
            // Очищаем контекст после проверки разрешений.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что деактивация администратора исключает его дальнейший доступ, даже при устаревших claims.
    /// </summary>
    /// <returns>Задача проверки отказа валидатора и транзакционной повторной проверки.</returns>
    [Fact]
    public async Task DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied()
    {
        // Готовим администратора, вход и действующий снимок сессии с ролью Admin.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            // Деактивируем владельца в другом контексте после успешного входа.
            await using (AsyncServiceScope mutationScope = Services.CreateAsyncScope())
            {
                IdentityDbContext dbContext =
                    mutationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                User user =
                    await dbContext.Users.SingleAsync(
                        item => item.Id == owner.Id,
                        TestToken);
                user.Deactivate();
                await dbContext.SaveChangesAsync(TestToken);
            }

            // Следующая проверка токена обязана вернуть единый безопасный отказ.
            Result<ValidatedSession, OperationError> nextValidation =
                await ValidateSessionAsync(login.SessionToken);
            OperationError error = Assert.IsType<OperationError>(nextValidation.Value);
            Assert.Equal(
                IdentityErrorCodes.InvalidSession,
                error.Code);

            // Даже устаревшая личность Admin не проходит транзакционную проверку при попытке записи.
            await using AsyncServiceScope creationScope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                creationScope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
                new CreateUserCommand(
                    MemberEmail,
                    MemberUsername,
                    MemberPassword,
                    "Анна",
                    "Тестова",
                    UserRole.User),
                TestToken);

            Assert.IsType<CreateUserResult.Forbidden>(
                Assert.IsType<CreateUserResult>(outer.Value).Value);
            await AssertStoredCountsAsync(
                users: 1,
                roleAssignments: 1);
        }
        finally
        {
            // Очищаем устаревший контекст запроса.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что смена роли в БД отражается при следующей проверке сессии и закрывает административный доступ.
    /// </summary>
    /// <returns>Задача проверки актуальности роли и отказа декоратора.</returns>
    [Fact]
    public async Task RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline()
    {
        // Создаём администратора, входим и убеждаемся в исходной роли.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        Result<ValidatedSession, OperationError> firstValidation =
            await ValidateSessionAsync(login.SessionToken);
        Assert.Equal(
            UserRole.Admin,
            Assert.IsType<ValidatedSession>(firstValidation.Value).Role);

        // Подтверждаем почту до смены роли, чтобы проверить именно смену разрешений.
        await ConfirmMemberEmailAsync(owner.Id);

        // В другом контексте меняем системную роль владельца с Admin на User.
        await ReplaceRoleAsync(
            owner.Id,
            nameof(UserRole.User));

        // Следующая проверка той же сессии обязана вернуть User и новые права.
        Result<ValidatedSession, OperationError> secondValidation =
            await ValidateSessionAsync(login.SessionToken);
        ValidatedSession updated = Assert.IsType<ValidatedSession>(secondValidation.Value);
        Assert.Equal(
            UserRole.User,
            updated.Role);
        UseTrustedSession(updated);

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            ICurrentUser currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
            IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();

            Assert.True(currentUser.IsAuthenticated);
            Assert.Equal(
                UserRole.User,
                currentUser.Role);
            Assert.True(checker.IsAuthenticated);
            Assert.False(checker.HasPermission(IdentityPermissions.Users.Create));
            Assert.False(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));

            // Реальный конвейер обязан отказать до вызова валидации и обработчика.
            PipelineError error = await CreateUserExpectingPipelineErrorAsync(
                owner.Id,
                UserRole.Admin);
            Assert.IsType<Anonymizer.BuildingBlocks.Results.Forbidden>(error.Value);
            await AssertStoredCountsAsync(
                users: 1,
                roleAssignments: 1);
        }
        finally
        {
            // Очищаем контекст после смены роли.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что устаревший снимок Admin при уже изменённой роли в БД не позволяет выполнить запись.
    /// </summary>
    /// <returns>Задача проверки транзакционной защиты критичной операции.</returns>
    [Fact]
    public async Task StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser()
    {
        // Получаем проверенный снимок Admin до изменения прав в базе.
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession staleAdmin = await VerifySessionAsync(login.SessionToken);

        try
        {
            // Меняем роль в БД; в HTTP-контексте намеренно остаются прежние доверенные claims Admin.
            await ReplaceRoleAsync(
                owner.Id,
                nameof(UserRole.User));
            UseTrustedSession(staleAdmin);

            // Предварительный PermissionChecker видит Admin из claims и пропускает команду.
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            IPermissionChecker checker = scope.ServiceProvider.GetRequiredService<IPermissionChecker>();

            Assert.True(checker.HasPermission(IdentityPermissions.Users.Create));
            Assert.True(checker.HasPermission(IdentityPermissions.Users.CreateAdmin));

            // Транзакционная проверка UserRegistrationService читает БД и возвращает бизнес-отказ Forbidden.
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            Result<CreateUserResult, PipelineError> outer = await pipeline.ExecuteAsync(
                new CreateUserCommand(
                    SecondAdminEmail,
                    SecondAdminUsername,
                    SecondAdminPassword,
                    "Иван",
                    "Тестов",
                    UserRole.Admin),
                TestToken);

            CreateUserResult business = Assert.IsType<CreateUserResult>(outer.Value);

            Assert.IsType<CreateUserResult.Forbidden>(business.Value);
            await AssertStoredCountsAsync(
                users: 1,
                roleAssignments: 1);
        }
        finally
        {
            // Очищаем устаревшие claims запроса.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что обычный пользователь с некорректной командой получает Forbidden раньше ValidationFailed.
    /// </summary>
    /// <returns>Задача проверки порядка Authorization → Validation → Handler.</returns>
    [Fact]
    public async Task UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation()
    {
        // Готовим пользовательскую сессию и намеренно передаём полностью некорректные поля команды.
        await SetupAsync();
        await RegisterMemberAsync();
        LoginResult.Authenticated login = await LoginAsync(
            MemberEmail,
            MemberPassword);
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            var invalid = new CreateUserCommand(
                "not-an-email",
                " ",
                "short",
                "Анна2",
                " ",
                (UserRole)99,
                "2");
            Result<CreateUserResult, PipelineError> outer =
                await pipeline.ExecuteAsync(
                    invalid,
                    TestToken);

            PipelineError error = Assert.IsType<PipelineError>(outer.Value);

            Assert.IsType<Anonymizer.BuildingBlocks.Results.Forbidden>(error.Value);
            await AssertStoredCountsAsync(
                users: 2,
                roleAssignments: 2);
        }
        finally
        {
            // Очищаем пользовательский HTTP-контекст.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Проверяет, что администратор с некорректной командой получает ошибки валидации, а не Forbidden.
    /// </summary>
    /// <returns>Задача проверки бизнес-порядка валидации после авторизации.</returns>
    [Fact]
    public async Task AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite()
    {
        // Готовим проверенную административную сессию.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        ValidatedSession session = await VerifySessionAsync(login.SessionToken);
        UseTrustedSession(session);

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<
                    IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
            var invalid = new CreateUserCommand(
                "not-an-email",
                " ",
                "short",
                "Анна2",
                " ",
                (UserRole)99,
                "2");
            Result<CreateUserResult, PipelineError> outer =
                await pipeline.ExecuteAsync(
                    invalid,
                    TestToken);

            PipelineError error = Assert.IsType<PipelineError>(outer.Value);
            ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);
            Assert.Contains(
                failed.Errors,
                item => item.Field == "role");
            Assert.All(
                failed.Errors,
                item => Assert.False(string.IsNullOrWhiteSpace(item.Message)));
            await AssertStoredCountsAsync(
                users: 1,
                roleAssignments: 1);
        }
        finally
        {
            // Очищаем административный контекст запроса.
            ClearHttpContext();
        }
    }

    /// <summary>
    /// Выполняет самостоятельную регистрацию после setup и возвращает созданный профиль User.
    /// </summary>
    /// <returns>Профиль созданного обычного пользователя.</returns>
    private async Task<UserDto> RegisterMemberAsync()
    {
        // Регистрация анонимная и идёт через реально зарегистрированный конвейер.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>>();
        Result<RegisterResult, PipelineError> outer = await pipeline.ExecuteAsync(
            new RegisterCommand(
                MemberEmail,
                MemberUsername,
                MemberPassword,
                "Анна",
                "Тестова"),
            TestToken);
        RegisterResult business = Assert.IsType<RegisterResult>(outer.Value);
        UserDto member = Assert.IsType<UserDto>(business.Value);
        await ConfirmMemberEmailAsync(member.Id);

        return member;
    }

    /// <summary>
    /// Проверяет токен через реальный валидатор и возвращает доверенный снимок сессии.
    /// </summary>
    /// <param name="token">Сырой токен действующей серверной сессии.</param>
    /// <returns>Проверенный снимок сессии с актуальной ролью.</returns>
    private async Task<ValidatedSession> VerifySessionAsync(string token)
    {
        // Возвращаем только то, что вернул реальный SessionValidator; HttpContext задаёт вызывающий тест.
        Result<ValidatedSession, OperationError> result = await ValidateSessionAsync(token);

        return Assert.IsType<ValidatedSession>(result.Value);
    }

    /// <summary>
    /// Вызывает реальный <see cref="ISessionValidator"/> в отдельной области зависимостей.
    /// </summary>
    /// <param name="token">Предъявленный токен сессии.</param>
    /// <returns>Результат проверки сессии.</returns>
    private async Task<Result<ValidatedSession, OperationError>> ValidateSessionAsync(string token)
    {
        // Каждое обращение получает независимый scoped-валидатор и не отслеживает сущности.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();

        return await validator.ValidateAsync(
            token,
            TestToken);
    }

    /// <summary>
    /// Создаёт синтетический <see cref="ClaimsPrincipal"/> из проверенного снимка сессии и кладёт его в HTTP-контекст.
    /// </summary>
    /// <param name="session">Успешный результат проверки серверной сессии.</param>
    private void UseTrustedSession(ValidatedSession session)
    {
        // Будущий AuthenticationHandler сформирует ровно такие claims только после проверки сессии.
        Assert.True(UserRoleExtensions.TryGetRoleName(
            session.Role,
            out string roleName));
        var identity = new ClaimsIdentity(authenticationType: "TestSession");
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            session.UserId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            session.SessionId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            roleName));
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    /// <summary>
    /// Очищает тестовый HTTP-контекст после завершения сценария.
    /// </summary>
    private void ClearHttpContext()
    {
        // Убираем AsyncLocal, чтобы доверенные claims не протекали в соседние проверки.
        Services.GetRequiredService<IHttpContextAccessor>().HttpContext = null;
    }

    /// <summary>
    /// Выполняет административное создание и ожидает отказа конвейера из-за недостатка прав.
    /// </summary>
    /// <param name="callerId">Идентификатор пользователя в утверждённом тестом контексте.</param>
    /// <param name="role">Запрошенная роль нового пользователя.</param>
    /// <returns><see cref="PipelineError"/>, содержащий ожидаемый отказ.</returns>
    private async Task<PipelineError> CreateUserExpectingPipelineErrorAsync(
        Guid callerId,
        UserRole role)
    {
        // Получаем scoped-зависимости текущего запроса в отдельной области.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();

        Assert.NotNull(accessor.HttpContext);

        ICurrentUser currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        Assert.Equal(
            callerId,
            currentUser.UserId);

        // Запускаем реальный конвейер: отказ авторизации обязан произойти до валидации и обработчика.
        IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<
                IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>>();
        var command = new CreateUserCommand(
            "new@example.test",
            "new.user",
            MemberPassword,
            "Новый",
            "Тестов",
            role);
        Result<CreateUserResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                command,
                TestToken);

        return Assert.IsType<PipelineError>(outer.Value);
    }

    /// <summary>
    /// Заменяет единственное назначение системной роли пользователя в отдельном контексте БД.
    /// </summary>
    /// <param name="userId">Идентификатор пользователя.</param>
    /// <param name="roleName">Точное каноническое имя новой роли.</param>
    /// <returns>Задача изменения назначений ролей.</returns>
    private async Task ReplaceRoleAsync(
        Guid userId,
        string roleName)
    {
        // Меняем только назначение роли, оставляя действующую серверную сессию для следующей проверки.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM identity.user_roles WHERE user_id = {userId};
            INSERT INTO identity.user_roles (user_id, role_id)
            SELECT {userId}, id FROM identity.roles WHERE name = {roleName};
            """,
            TestToken);
    }

    /// <summary>
    /// Проверяет фактические числа пользователей и назначений ролей в отдельном контексте без отслеживания.
    /// </summary>
    /// <param name="users">Ожидаемое число пользователей.</param>
    /// <param name="roleAssignments">Ожидаемое число назначений ролей.</param>
    /// <returns>Задача проверки состояния PostgreSQL.</returns>
    private async Task AssertStoredCountsAsync(
        int users,
        int roleAssignments)
    {
        // Новый контекст читает только зафиксированное состояние базы.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.Equal(
            users,
            await dbContext.Users.AsNoTracking().CountAsync(TestToken));
        Assert.Equal(
            roleAssignments,
            await dbContext.UserRoles.AsNoTracking().CountAsync(TestToken));
    }
}

using System.Security.Claims;

using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.GetCurrentUser;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет сквозной вход, чтение профиля и административное создание пользователя
/// с настоящими адаптерами модуля и реальным PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityAuthenticationTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт изолированное окружение с настоящими зависимостями модуля.
    /// </summary>
    /// <param name="fixture">Экземпляр PostgreSQL.</param>
    public IdentityAuthenticationTests(PostgresDatabaseFixture fixture)
        : base(fixture)
    {
        // Штатная регистрация зависимостей используется без подмен портов.
    }

    /// <summary>
    /// Проверяет, что успешный вход сохраняет только хеш токена, срок 12 часов и не меняет хеш пароля.
    /// </summary>
    /// <returns>Задача сквозной проверки входа.</returns>
    [Fact]
    public async Task Login_ValidCredentials_PersistsOnlyTokenHashAndKeepsPasswordHash()
    {
        // Создаём администратора штатным сценарием первичной настройки.
        UserDto owner = await SetupAsync();
        string passwordHashBefore;

        await using (AsyncServiceScope beforeScope = Services.CreateAsyncScope())
        {
            IdentityDbContext beforeDbContext = beforeScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User before = await beforeDbContext.Users.AsNoTracking().SingleAsync(
                user => user.Id == owner.Id,
                TestToken);
            passwordHashBefore = before.PasswordHash!;

            Assert.False(string.IsNullOrWhiteSpace(passwordHashBefore));
        }

        // Входим с email в другом регистре и пробелами по краям: команда нормализует адрес.
        LoginResult.Authenticated login = await LoginAsync("  OWNER@EXAMPLE.TEST  ");

        Assert.Equal(owner, login.User);
        Assert.True(SessionTokenFormat.IsValid(login.SessionToken));

        // Проверяем сохранённую сессию в новом контексте без отслеживания.
        await using AsyncServiceScope readScope = Services.CreateAsyncScope();
        IServiceProvider services = readScope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        ISessionTokenService tokens = services.GetRequiredService<ISessionTokenService>();
        string expectedHash = tokens.Hash(login.SessionToken);
        Session session = await dbContext.Sessions.AsNoTracking().SingleAsync(
            item => item.TokenHash == expectedHash,
            TestToken);

        Assert.Equal(owner.Id, session.UserId);
        Assert.Null(session.RevokedAtUtc);
        Assert.Equal(SessionLifetime.Default, session.ExpiresAtUtc - session.CreatedAtUtc);
        Assert.Equal(login.ExpiresAtUtc.Ticks / 10, session.ExpiresAtUtc.Ticks / 10);
        Assert.NotEqual(login.SessionToken, session.TokenHash);
        Assert.Equal(expectedHash, session.TokenHash);
        Assert.Equal(64, session.TokenHash.Length);

        // Вход не выполняет неявный rehash: сохранённый хеш пароля остаётся прежним.
        User ownerAfterLogin = await dbContext.Users.AsNoTracking().SingleAsync(
            user => user.Id == owner.Id,
            TestToken);

        Assert.Equal(passwordHashBefore, ownerAfterLogin.PasswordHash);
        Assert.Equal(1, await dbContext.Sessions.CountAsync(TestToken));
    }

    /// <summary>
    /// Проверяет, что неизвестный email, неверный пароль и деактивация не создают сессий.
    /// </summary>
    /// <returns>Задача проверки отказов входа.</returns>
    [Fact]
    public async Task Login_UnavailableCredentials_LeavesSessionsEmpty()
    {
        // Все отказы имеют одинаковый тип и не изменяют хранилище.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        IdentityDbContext dbContext = services.GetRequiredService<IdentityDbContext>();
        LoginResult missing = await SendAsync<LoginCommand, LoginResult>(
            services,
            new LoginCommand(
                "none@example.test",
                OwnerPassword));
        LoginResult wrong = await SendAsync<LoginCommand, LoginResult>(
            services,
            new LoginCommand(
                OwnerEmail,
                "different-password"));

        Assert.IsType<LoginResult.InvalidCredentials>(missing.Value);
        Assert.IsType<LoginResult.InvalidCredentials>(wrong.Value);

        // После деактивации даже верный пароль не создаёт сессию.
        User user = await dbContext.Users.SingleAsync(
            item => item.Id == owner.Id,
            TestToken);
        user.Deactivate();
        await dbContext.SaveChangesAsync(TestToken);
        LoginResult disabled = await SendAsync<LoginCommand, LoginResult>(
            services,
            new LoginCommand(
                OwnerEmail,
                OwnerPassword));

        Assert.IsType<LoginResult.InvalidCredentials>(disabled.Value);
        Assert.False(await dbContext.Sessions.AsNoTracking().AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет, что повреждённое обязательное поле профиля не позволяет войти и не создаёт сессию.
    /// </summary>
    /// <returns>Задача проверки отказа входа с повреждённым профилем.</returns>
    [Fact]
    public async Task Login_CorruptedStoredProfile_ReturnsInvalidCredentialsWithoutSession()
    {
        // Портим сохранённое имя после нормальной регистрации, имитируя повреждённые данные БД.
        UserDto owner = await SetupAsync();
        await using AsyncServiceScope corruptScope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = corruptScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET first_name = {"   "} WHERE id = {owner.Id}",
            TestToken);

        // Пароль верен, но профиль непригоден: сценарий возвращает общий отказ и не выпускает сессию.
        await using AsyncServiceScope loginScope = Services.CreateAsyncScope();
        LoginResult result = await SendAsync<LoginCommand, LoginResult>(
            loginScope.ServiceProvider,
            new LoginCommand(
                OwnerEmail,
                OwnerPassword));
        LoginResult.InvalidCredentials failed = Assert.IsType<LoginResult.InvalidCredentials>(result.Value);

        Assert.Equal("Учётная запись не содержит имени.", failed.Message);
        Assert.DoesNotContain(OwnerEmail, failed.Message);
        Assert.DoesNotContain(OwnerPassword, failed.Message);

        IdentityDbContext readDbContext = loginScope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.False(await readDbContext.Sessions.AsNoTracking().AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет, что реальный <c>CurrentUser</c> читает доверенные claims и профиль возвращается без ранее созданной сессии.
    /// </summary>
    /// <returns>Задача проверки чтения профиля по доверенной личности.</returns>
    [Fact]
    public async Task GetCurrentUser_WithTrustedClaims_ReturnsProfileDto()
    {
        // Создаём пользователя и синтетическую аутентифицированную личность с согласованными claims.
        UserDto owner = await SetupAsync();
        var sessionId = Guid.NewGuid();
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = CreateHttpContext(
            owner.Id,
            sessionId);

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            ICurrentUser currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();

            Assert.Equal(owner.Id, currentUser.UserId);
            Assert.Equal(sessionId, currentUser.SessionId);

            // Обработчик читает актуальный профиль из БД по идентификатору доверенной личности.
            IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>> pipeline =
                scope.ServiceProvider.GetRequiredService<
                    IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>>();
            Result<GetCurrentUserResult, PipelineError> result =
                await pipeline.ExecuteAsync(
                    new GetCurrentUserQuery(),
                    TestToken);
            GetCurrentUserResult business = Assert.IsType<GetCurrentUserResult>(result.Value);

            Assert.Equal(owner, Assert.IsType<UserDto>(business.Value));
        }
        finally
        {
            // Очищаем окружающий AsyncLocal, чтобы контекст не протекал в другие проверки.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Проверяет, что административное создание через реальный <c>ICurrentUser</c> авторизует активного администратора.
    /// </summary>
    /// <returns>Задача проверки административного создания с доверенной личностью.</returns>
    [Fact]
    public async Task CreateUser_WithTrustedAdminClaims_CreatesUserWithRole()
    {
        // Создаём администратора и задаём доверенную личность его сессии в HttpContext.
        UserDto owner = await SetupAsync();
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = CreateHttpContext(
            owner.Id,
            Guid.NewGuid());

        try
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var command = new CreateUserCommand(
                "other@example.test",
                "other",
                OwnerPassword,
                "Иван",
                "Тестов",
                UserRole.Admin);

            // Реальный CurrentUser передаёт идентификатор администратора, а сервис проверяет роль по БД.
            CreateUserResult result = await SendAsync<CreateUserCommand, CreateUserResult>(
                scope.ServiceProvider,
                command);
            UserDto created = Assert.IsType<UserDto>(result.Value);

            Assert.Equal(UserRole.Admin, created.Role);
            Assert.Equal("other@example.test", created.Email);

            // Созданная запись сохранена и активна, сессия для неё не выпускалась.
            IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            User stored = await dbContext.Users.AsNoTracking().SingleAsync(
                user => user.Id == created.Id,
                TestToken);

            Assert.True(stored.IsActive);
            Assert.False(await dbContext.Sessions.AsNoTracking().AnyAsync(
                session => session.UserId == created.Id,
                TestToken));
        }
        finally
        {
            // Очищаем контекст текущего запроса после проверки.
            accessor.HttpContext = null;
        }
    }

    /// <summary>
    /// Создаёт синтетический <see cref="HttpContext"/> с аутентифицированной личностью и claims сессии.
    /// </summary>
    /// <param name="userId">Идентификатор аутентифицированного пользователя.</param>
    /// <param name="sessionId">Идентификатор проверенной серверной сессии.</param>
    /// <returns>HTTP-контекст с доверенными claims для теста адаптера.</returns>
    private static DefaultHttpContext CreateHttpContext(
        Guid userId,
        Guid sessionId)
    {
        // AuthenticationType делает identity аутентифицированной; реальный обработчик аутентификации в этой задаче не реализуется.
        var identity = new ClaimsIdentity(authenticationType: "TestSession");
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            userId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            sessionId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            nameof(UserRole.Admin)));

        return new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }
}

using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Authorization;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет связь серверной сессии с пользователем и разрешениями HTTP-запроса.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SessionAuthenticationTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Создаёт отдельную базу для проверки аутентификации.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public SessionAuthenticationTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и подключает службы Identity.
    }

    /// <summary>
    /// Проверяет актуальность роли и разрешений для двух запросов с одним токеном.
    /// </summary>
    /// <returns>Задача проверки личности до и после смены роли.</returns>
    [Fact]
    public async Task Authenticate_RoleChanged_UpdatesPermissionsOnNextRequest()
    {
        // Входим через штатный конвейер и находим идентификатор единственной сессии.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid sessionId = await dbContext.Sessions.Select(session => session.Id).SingleAsync(TestToken);

        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development",
            logs);
        await AssertIdentityAsync(
            host,
            login,
            sessionId,
            UserRole.Admin);

        // Подтверждённая почта сохраняет действительность сессии после смены роли.
        await ConfirmMemberEmailAsync(login.User.Id);

        // Меняем назначение в базе, сохраняя выданный при входе токен.
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            UPDATE identity.user_roles
            SET role_id = (SELECT id FROM identity.roles WHERE name = {nameof(UserRole.User)})
            WHERE user_id = {login.User.Id}
            """,
            TestToken);

        await AssertIdentityAsync(
            host,
            login,
            sessionId,
            UserRole.User);
        AssertTokenNotLogged(
            logs,
            login.SessionToken);
    }

    /// <summary>
    /// Смена роли неподтверждённого администратора на User делает существующий токен недействительным.
    /// </summary>
    [Fact]
    public async Task Authenticate_UnconfirmedAdminDemotedToUser_ClearsCookieAndAllowsAnonymousRequest()
    {
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid sessionId = await dbContext.Sessions.Select(session => session.Id).SingleAsync(TestToken);

        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development",
            logs);
        await AssertIdentityAsync(
            host,
            login,
            sessionId,
            UserRole.Admin);

        // Администратор мог войти без подтверждения, но теперь к нему применяются условия роли User.
        Assert.False(await dbContext.Users
            .Where(user => user.Id == login.User.Id)
            .Select(user => user.EmailConfirmed)
            .SingleAsync(TestToken));
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            UPDATE identity.user_roles
            SET role_id = (SELECT id FROM identity.roles WHERE name = {nameof(UserRole.User)})
            WHERE user_id = {login.User.Id}
            """,
            TestToken);

        HttpContext response = await host.Server.SendAsync(
            context =>
            {
                context.Request.Scheme = "https";
                context.Request.Path = "/openapi/v1.json";
                context.Request.Headers.Cookie = $"__Host-anonymizer.session={login.SessionToken}";
            },
            TestToken);

        Assert.Equal(
            StatusCodes.Status200OK,
            response.Response.StatusCode);
        Assert.Empty(response.User.Claims);
        Assert.False(response.User.Identity?.IsAuthenticated);
        Assert.Single(response.Response.GetTypedHeaders().SetCookie);
        AssertTokenNotLogged(
            logs,
            login.SessionToken);
    }

    /// <summary>
    /// Проверяет удаление отозванной сессии с сохранением доступа к публичному маршруту.
    /// </summary>
    /// <returns>Задача проверки ответа и журналов хоста.</returns>
    [Fact]
    public async Task Authenticate_RevokedSession_ClearsCookieAndAllowsAnonymousRequest()
    {
        // Смена пароля отзывает все ранее выданные сессии владельца.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        await ChangeOwnerPasswordAsync();

        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development",
            logs);
        HttpContext response = await host.Server.SendAsync(
            context =>
        {
            context.Request.Scheme = "https";
            context.Request.Path = "/openapi/v1.json";
            context.Request.Headers.Cookie = $"__Host-anonymizer.session={login.SessionToken}";
        },
            TestToken);

        // Публичный маршрут остаётся доступен, но личность не установлена.
        Assert.Equal(
            StatusCodes.Status200OK,
            response.Response.StatusCode);
        Assert.Empty(response.User.Claims);
        Assert.False(response.User.Identity?.IsAuthenticated);
        Assert.Single(response.Response.GetTypedHeaders().SetCookie);
        AssertTokenNotLogged(
            logs,
            login.SessionToken);
    }

    /// <summary>
    /// Сверяет личность и разрешения внутри действующей области запроса.
    /// </summary>
    /// <param name="host">Приложение с настоящей схемой аутентификации.</param>
    /// <param name="login">Результат первоначального входа.</param>
    /// <param name="sessionId">Идентификатор сессии в базе.</param>
    /// <param name="role">Ожидаемая роль на момент запроса.</param>
    /// <returns>Задача проверки одного запроса.</returns>
    private async Task AssertIdentityAsync(
        WebApiTestFactory host,
        LoginResult.Authenticated login,
        Guid sessionId,
        UserRole role)
    {
        // Проверяем службы до освобождения контекста запроса, без дополнительного маршрута в приложении.
        HttpContext response = await host.Server.SendAsync(
            context =>
        {
            context.Request.Scheme = "https";
            context.Request.Path = "/openapi/v1.json";
            context.Request.Headers.Cookie = $"ui=compact; __Host-anonymizer.session={login.SessionToken}; theme=dark";
            context.Request.Headers["X-Role"] = "Admin";

            context.Response.OnStarting(() =>
            {
                ICurrentUser user = context.RequestServices.GetRequiredService<ICurrentUser>();
                IPermissionChecker checker = context.RequestServices.GetRequiredService<IPermissionChecker>();

                Assert.True(user.IsAuthenticated);
                Assert.Equal(
                    login.User.Id,
                    user.UserId);
                Assert.Equal(
                    sessionId,
                    user.SessionId);
                Assert.Equal(
                    role,
                    user.Role);
                Assert.Equal(
                    role == UserRole.Admin,
                    checker.HasPermission(IdentityPermissions.Users.Create));

                return Task.CompletedTask;
            });
        },
            TestToken);

        // В личности нет дополнительных данных профиля и токена. Срок сессии не продлевается.
        Assert.Equal(
            StatusCodes.Status200OK,
            response.Response.StatusCode);
        Assert.False(response.Response.Headers.ContainsKey("Set-Cookie"));
        Assert.Equal(
            3,
            response.User.Claims.Count());
        Assert.Equal(
            login.User.Id.ToString(),
            response.User.FindFirst(IdentityClaimTypes.UserId)?.Value);
        Assert.Equal(
            sessionId.ToString(),
            response.User.FindFirst(IdentityClaimTypes.SessionId)?.Value);
        Assert.True(response.User.IsInRole(role.ToString()));
    }

    /// <summary>
    /// Проверяет отсутствие токена в сообщениях и исключениях хоста.
    /// </summary>
    /// <param name="logs">Записи проверяемого хоста.</param>
    /// <param name="token">Токен проверяемой сессии.</param>
    private static void AssertTokenNotLogged(
        RecordingLoggerProvider logs,
        string token)
    {
        // При нарушении не выводим токен в сообщение теста.
        bool leaked = logs.Entries.Any(entry =>
            entry.Message.Contains(
                token,
                StringComparison.Ordinal)
            || entry.ExceptionText?.Contains(
                token,
                StringComparison.Ordinal) == true);
        Assert.False(leaked);
    }
}

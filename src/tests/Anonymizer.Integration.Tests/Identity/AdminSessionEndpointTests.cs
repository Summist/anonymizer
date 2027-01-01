using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет административный просмотр и отзыв серверных сессий через HTTP.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AdminSessionEndpointTests : IdentityDatabaseTestBase
{
    private const string MemberEmail = "member@example.test";
    private const string MemberPassword = "member-test-password";
    private const string CsrfHeader = "X-CSRF-TOKEN";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public AdminSessionEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции Identity.
    }

    /// <summary>
    /// Администратор видит только активные сессии заданного владельца и может отозвать выбранную или все.
    /// </summary>
    /// <returns>Задача проверки списка, отзыва и изоляции владельцев.</returns>
    [Fact]
    public async Task Admin_CanReadAndRevokeMemberSessions()
    {
        UserDto owner = await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient admin = CreateBrowser(host);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);

        await LoginBrowserAsync(
            admin,
            OwnerEmail,
            OwnerPassword);

        string firstToken = await LoginBrowserAsync(
            first,
            MemberEmail,
            MemberPassword);
        string secondToken = await LoginBrowserAsync(
            second,
            MemberEmail,
            MemberPassword);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session[] memberSessions = await dbContext.Sessions
            .AsNoTracking()
            .Where(session => session.UserId == member.Id)
            .ToArrayAsync(TestToken);

        Guid adminSessionId = await dbContext.Sessions
            .Where(session => session.UserId == owner.Id)
            .Select(session => session.Id)
            .SingleAsync(TestToken);

        string path = GetSessionsPath(member.Id);
        using HttpResponseMessage list = await admin.GetAsync(
            path,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            list.StatusCode);
        Assert.True(list.Headers.CacheControl?.NoStore);
        Assert.False(list.Headers.Contains("Set-Cookie"));

        string json = await list.Content.ReadAsStringAsync(TestToken);
        using var document = JsonDocument.Parse(json);
        JsonElement[] items = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(
            2,
            items.Length);
        Assert.Equal(
            memberSessions.Select(session => session.Id).Order(),
            items.Select(item => item.GetProperty("sessionId").GetGuid()).Order());

        foreach (JsonElement item in items)
        {
            Assert.Equal(
                7,
                item.EnumerateObject().Count());
            Assert.False(item.GetProperty("isCurrent").GetBoolean());
            Assert.True(item.TryGetProperty(
                "createdAtUtc",
                out _));
            Assert.True(item.TryGetProperty(
                "expiresAtUtc",
                out _));
            Assert.True(item.TryGetProperty(
                "lastActivityAtUtc",
                out _));
            Assert.True(item.TryGetProperty(
                "ipAddress",
                out _));
            Assert.True(item.TryGetProperty(
                "userAgent",
                out _));
        }

        Assert.DoesNotContain(
            firstToken,
            json,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            secondToken,
            json,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            MemberEmail,
            json,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            MemberPassword,
            json,
            StringComparison.Ordinal);

        foreach (Session session in memberSessions)
        {
            Assert.DoesNotContain(
                session.TokenHash,
                json,
                StringComparison.OrdinalIgnoreCase);
        }

        // Идентификатор чужой выбранной сессии не позволяет обойти проверку принадлежности.
        using HttpResponseMessage wrongOwner = await DeleteAsync(
            admin,
            $"{path}/{adminSessionId}");
        await AssertUnavailableAsync(wrongOwner);

        Guid selectedId = memberSessions[0].Id;
        using HttpResponseMessage selected = await DeleteAsync(
            admin,
            $"{path}/{selectedId}");
        await AssertRevokedAsync(selected);

        Session revoked = await dbContext.Sessions
            .AsNoTracking()
            .SingleAsync(
                session => session.Id == selectedId,
                TestToken);
        Assert.NotNull(revoked.RevokedAtUtc);
        Assert.Equal(
            owner.Id,
            revoked.RevokedByUserId);
        Assert.Equal(
            SessionRevocationReason.Administrator,
            revoked.RevocationReason);

        // Массовый отзыв применяется только к оставшимся устройствам заданного владельца.
        using HttpResponseMessage all = await DeleteAsync(
            admin,
            path);
        await AssertRevokedAsync(all);

        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.UserId == member.Id && session.RevokedAtUtc == null,
            TestToken));

        using HttpResponseMessage firstProfile = await first.GetAsync(
            "/api/auth/me",
            TestToken);
        using HttpResponseMessage secondProfile = await second.GetAsync(
            "/api/auth/me",
            TestToken);
        using HttpResponseMessage adminProfile = await admin.GetAsync(
            "/api/auth/me",
            TestToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            firstProfile.StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            secondProfile.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            adminProfile.StatusCode);
    }

    /// <summary>
    /// Маршруты чужих сессий недоступны без входа или без административного разрешения.
    /// </summary>
    /// <returns>Задача проверки конвейера авторизации.</returns>
    [Fact]
    public async Task AdminRoutes_RequireAuthenticationAndPermissions()
    {
        UserDto owner = await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient anonymous = CreateBrowser(host);
        using HttpClient user = CreateBrowser(host);

        await LoginBrowserAsync(
            user,
            MemberEmail,
            MemberPassword);

        // Берём существующий идентификатор сессии; обычный пользователь не получает административных прав даже на себя.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid sessionId = await dbContext.Sessions
            .Where(session => session.UserId == member.Id)
            .Select(session => session.Id)
            .SingleAsync(TestToken);

        string path = GetSessionsPath(owner.Id);

        using HttpResponseMessage anonymousList = await anonymous.GetAsync(
            path,
            TestToken);
        using HttpResponseMessage anonymousDelete = await DeleteAsync(
            anonymous,
            $"{path}/{sessionId}");
        using HttpResponseMessage anonymousAll = await DeleteAsync(
            anonymous,
            path);

        foreach (HttpResponseMessage response in new[] { anonymousList, anonymousDelete, anonymousAll })
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }

        string self = GetSessionsPath(member.Id);
        using HttpResponseMessage userList = await user.GetAsync(
            self,
            TestToken);
        using HttpResponseMessage userDelete = await DeleteAsync(
            user,
            $"{self}/{sessionId}");
        using HttpResponseMessage userAll = await DeleteAsync(
            user,
            self);

        foreach (HttpResponseMessage response in new[] { userList, userDelete, userAll })
        {
            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }

        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Запросы административного отзыва требуют актуальный токен защиты.
    /// </summary>
    /// <param name="all">Признак массового отзыва.</param>
    /// <returns>Задача проверки отказа CSRF без изменений в базе.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminDelete_RejectsMissingAndStaleCsrf(bool all)
    {
        await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await LoginAsync(
            MemberEmail,
            MemberPassword);

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient admin = CreateBrowser(host);
        string anonymousToken = await GetCsrfTokenAsync(admin);

        await LoginBrowserAsync(
            admin,
            OwnerEmail,
            OwnerPassword);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid sessionId = await dbContext.Sessions
            .Where(session => session.UserId == member.Id)
            .Select(session => session.Id)
            .SingleAsync(TestToken);

        string path = GetSessionsPath(member.Id);

        if (!all)
        {
            path += $"/{sessionId}";
        }

        using HttpResponseMessage missing = await admin.DeleteAsync(
            path,
            TestToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            path);
        request.Headers.Add(
            CsrfHeader,
            anonymousToken);
        using HttpResponseMessage stale = await admin.SendAsync(
            request,
            TestToken);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            missing.StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            stale.StatusCode);
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.UserId == member.Id && session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Пустые идентификаторы проходят через валидацию, недоступные цели скрываются единым отказом.
    /// </summary>
    /// <returns>Задача проверки ошибок запроса и сохранения действующей административной сессии.</returns>
    [Fact]
    public async Task AdminRoutes_ValidateAndHideUnavailableTargets()
    {
        UserDto owner = await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient admin = CreateBrowser(host);

        await LoginBrowserAsync(
            admin,
            OwnerEmail,
            OwnerPassword);

        string invalid = GetSessionsPath(Guid.Empty);
        using HttpResponseMessage invalidList = await admin.GetAsync(
            invalid,
            TestToken);
        using HttpResponseMessage invalidAll = await DeleteAsync(
            admin,
            invalid);
        using HttpResponseMessage invalidSelected = await DeleteAsync(
            admin,
            $"{GetSessionsPath(owner.Id)}/{Guid.Empty}");

        foreach (HttpResponseMessage response in new[] { invalidList, invalidAll, invalidSelected })
        {
            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }

        string unknown = GetSessionsPath(Guid.NewGuid());
        using HttpResponseMessage missingList = await admin.GetAsync(
            unknown,
            TestToken);
        using HttpResponseMessage missingAll = await DeleteAsync(
            admin,
            unknown);
        using HttpResponseMessage missingSelected = await DeleteAsync(
            admin,
            $"{unknown}/{Guid.NewGuid()}");

        await AssertUnavailableAsync(missingList);
        await AssertUnavailableAsync(missingAll);
        await AssertUnavailableAsync(missingSelected);

        // Домен не допускает отзыв собственных сессий через административный маршрут.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid sessionId = await dbContext.Sessions
            .Select(session => session.Id)
            .SingleAsync(TestToken);

        string self = GetSessionsPath(owner.Id);
        using HttpResponseMessage ownSelected = await DeleteAsync(
            admin,
            $"{self}/{sessionId}");
        using HttpResponseMessage ownAll = await DeleteAsync(
            admin,
            self);

        await AssertUnavailableAsync(ownSelected);
        await AssertUnavailableAsync(ownAll);

        using HttpResponseMessage profile = await admin.GetAsync(
            "/api/auth/me",
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }

    /// <summary>
    /// Технический конфликт доменного отзыва не раскрывает данные и не завершает сессию.
    /// </summary>
    /// <returns>Задача проверки безопасного ответа при некорректном времени отзыва.</returns>
    [Fact]
    public async Task AdminDelete_ConflictDoesNotRevokeSession()
    {
        await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await LoginAsync(
            MemberEmail,
            MemberPassword);

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient admin = CreateBrowser(host);

        await LoginBrowserAsync(
            admin,
            OwnerEmail,
            OwnerPassword);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.sessions SET created_at_utc = now() + interval '1 minute' WHERE user_id = {member.Id}",
            TestToken);

        using HttpResponseMessage response = await DeleteAsync(
            admin,
            GetSessionsPath(member.Id));

        Assert.Equal(
            HttpStatusCode.Conflict,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.UserId == member.Id && session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Создаёт обычного пользователя с подтверждённым адресом.
    /// </summary>
    /// <returns>Профиль зарегистрированного пользователя.</returns>
    private async Task<UserDto> RegisterMemberAsync()
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var command = new RegisterCommand(
            MemberEmail,
            "member",
            MemberPassword,
            "Анна",
            "Тестова");

        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            command);

        UserDto member = Assert.IsType<UserDto>(result.Value);
        await ConfirmMemberEmailAsync(member.Id);

        return member;
    }

    /// <summary>
    /// Создаёт независимый браузер с поддержкой защищённых cookie.
    /// </summary>
    /// <param name="host">Тестовый хост приложения.</param>
    /// <returns>Клиент HTTPS.</returns>
    private static HttpClient CreateBrowser(WebApiTestFactory host)
    {
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Возвращает адрес административного ресурса сессий владельца.
    /// </summary>
    /// <param name="userId">Идентификатор владельца.</param>
    /// <returns>Относительный путь ресурса.</returns>
    private static string GetSessionsPath(Guid userId)
    {
        return $"/api/auth/users/{userId}/sessions";
    }

    /// <summary>
    /// Выполняет вход и сохраняет cookie браузера.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <param name="email">Адрес пользователя.</param>
    /// <param name="password">Пароль пользователя.</param>
    /// <returns>Сырой токен исключительно для проверки его отсутствия в списке.</returns>
    private async Task<string> LoginBrowserAsync(
        HttpClient client,
        string email,
        string password)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/login");
        request.Headers.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));
        request.Content = JsonContent.Create(new { email, password });

        using HttpResponseMessage response = await client.SendAsync(
            request,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        SetCookieHeaderValue session = Assert.Single(
            response.Headers.GetValues("Set-Cookie").Select(header => SetCookieHeaderValue.Parse(header)),
            cookie => cookie.Name.Value == "__Host-anonymizer.session");

        return Assert.IsType<string>(session.Value.Value);
    }

    /// <summary>
    /// Получает свежий токен защиты для текущей личности браузера.
    /// </summary>
    /// <param name="client">Клиент с хранилищем cookie.</param>
    /// <returns>Токен заголовка изменяющего запроса.</returns>
    private async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        JsonElement body = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }

    /// <summary>
    /// Выполняет административный отзыв со свежим токеном защиты.
    /// </summary>
    /// <param name="client">Браузер инициатора.</param>
    /// <param name="path">Путь административного ресурса.</param>
    /// <returns>Ответ сервера на изменяющий запрос.</returns>
    private async Task<HttpResponseMessage> DeleteAsync(
        HttpClient client,
        string path)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            path);
        request.Headers.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));

        return await client.SendAsync(
            request,
            TestToken);
    }

    /// <summary>
    /// Проверяет, что административный отзыв не изменяет cookie инициатора.
    /// </summary>
    /// <param name="response">Ответ приложения.</param>
    /// <returns>Задача проверки успешного отзыва.</returns>
    private async Task AssertRevokedAsync(HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestToken));
    }

    /// <summary>
    /// Проверяет единый отказ для недоступной цели без персональных данных и сведений о принадлежности.
    /// </summary>
    /// <param name="response">Ответ приложения.</param>
    /// <returns>Задача проверки безопасного ответа.</returns>
    private async Task AssertUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.session_unavailable",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
    }
}

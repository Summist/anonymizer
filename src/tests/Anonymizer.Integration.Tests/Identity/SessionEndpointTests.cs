using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Application.Features.Login;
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
/// Проверяет профиль и завершение текущей сессии через HTTP.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SessionEndpointTests : IdentityDatabaseTestBase
{
    private const string ProfilePath = "/api/auth/me";
    private const string LogoutPath = "/api/auth/logout";
    private const string CsrfHeader = "X-CSRF-TOKEN";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public SessionEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и подключает службы Identity.
    }

    /// <summary>
    /// Проверяет доступ к собственному профилю до и после выхода.
    /// </summary>
    /// <returns>Задача проверки полного цикла сессии.</returns>
    [Fact]
    public async Task Logout_RevokesOnlyCurrentSession()
    {
        // Два браузера независимо входят в одну учётную запись.
        UserDto owner = await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);
        await LoginAsync(first);
        await LoginAsync(second);

        // Параметры запроса не позволяют выбрать другого владельца или изменить роль.
        string path = $"{ProfilePath}?userId={Guid.NewGuid()}&role=User";
        using HttpResponseMessage response = await first.GetAsync(
            path,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        JsonElement profile = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            3,
            profile.EnumerateObject().Count());
        Assert.Equal(
            owner.Id,
            profile.GetProperty("id").GetGuid());
        Assert.Equal(
            owner.Email,
            profile.GetProperty("email").GetString());
        Assert.Equal(
            "Admin",
            profile.GetProperty("role").GetString());

        // После выхода другой браузер по-прежнему может читать профиль.
        using HttpResponseMessage logout = await LogoutAsync(first);
        Assert.Equal(
            HttpStatusCode.NoContent,
            logout.StatusCode);
        Assert.Empty(await logout.Content.ReadAsByteArrayAsync(TestToken));
        Assert.True(logout.Headers.CacheControl?.NoStore);

        string header = Assert.Single(logout.Headers.GetValues("Set-Cookie"));
        var cookie = SetCookieHeaderValue.Parse(header);
        Assert.Equal(
            "__Host-anonymizer.session",
            cookie.Name.Value);
        Assert.True(cookie.Expires <= DateTimeOffset.UtcNow);
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal(
            SameSiteMode.Strict,
            cookie.SameSite);
        Assert.Equal(
            "/",
            cookie.Path.Value);
        Assert.False(cookie.Domain.HasValue);

        using HttpResponseMessage signedOut = await first.GetAsync(
            ProfilePath,
            TestToken);
        using HttpResponseMessage active = await second.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            signedOut.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            active.StatusCode);

        // Удаления cookie недостаточно. Сервер должен зафиксировать отзыв с причиной выхода.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session revoked = await dbContext.Sessions.AsNoTracking().SingleAsync(
            s => s.RevokedAtUtc != null,
            TestToken);
        Assert.Equal(
            owner.Id,
            revoked.RevokedByUserId);
        Assert.Equal(
            SessionRevocationReason.Logout,
            revoked.RevocationReason);
        Assert.Equal(
            1,
            await dbContext.Sessions.CountAsync(
                s => s.RevokedAtUtc == null,
                TestToken));
    }

    /// <summary>
    /// Проверяет отказ выхода без заголовка или с прежним анонимным токеном.
    /// </summary>
    /// <returns>Задача проверки защиты действующей сессии.</returns>
    [Fact]
    public async Task Logout_InvalidCsrf_KeepsSessionActive()
    {
        // Сохраняем токен, полученный до смены личности.
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        string anonymousToken = await GetCsrfTokenAsync(client);
        await LoginAsync(client);

        using HttpResponseMessage missing = await client.PostAsync(
            LogoutPath,
            null,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            missing.StatusCode);
        Assert.False(missing.Headers.Contains("Set-Cookie"));

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            LogoutPath);
        request.Headers.Add(
            CsrfHeader,
            anonymousToken);
        using HttpResponseMessage stale = await client.SendAsync(
            request,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            stale.StatusCode);
        Assert.False(stale.Headers.Contains("Set-Cookie"));

        // Оба отказа должны оставить сессию действующей.
        using HttpResponseMessage profile = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }

    /// <summary>
    /// Проверяет сохранение cookie при отказе домена зафиксировать отзыв.
    /// </summary>
    /// <returns>Задача проверки конфликта времени выхода.</returns>
    [Fact]
    public async Task Logout_RevocationBeforeCreation_KeepsSessionActive()
    {
        // Имитируем расхождение часов между выпуском сессии и выходом.
        UserDto owner = await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        await LoginAsync(client);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.sessions SET created_at_utc = now() + interval '1 minute' WHERE user_id = {owner.Id}",
            TestToken);

        // Клиент должен иметь возможность повторить выход, когда отзыв станет возможен.
        using HttpResponseMessage response = await LogoutAsync(client);
        Assert.Equal(
            HttpStatusCode.Conflict,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Сравнивает отказы для отсутствующей сессии и недоступного профиля.
    /// </summary>
    /// <returns>Задача проверки безопасного ответа и внутренней причины в журнале.</returns>
    [Fact]
    public async Task GetCurrentUser_UnavailableProfile_HidesReason()
    {
        // Сначала проверяем оба маршрута без сессии, но с корректной защитой выхода.
        UserDto owner = await SetupAsync();
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = CreateBrowser(host);

        using HttpResponseMessage anonymous = await client.GetAsync(
            ProfilePath,
            TestToken);
        using HttpResponseMessage logout = await LogoutAsync(client);
        string expected = await ReadUnauthorizedAsync(anonymous);
        Assert.Equal(
            expected,
            await ReadUnauthorizedAsync(logout));

        // Повреждаем поле, которое не участвует в проверке самой сессии.
        await LoginAsync(client);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET first_name = {"   "} WHERE id = {owner.Id}",
            TestToken);

        using HttpResponseMessage unavailable = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            expected,
            await ReadUnauthorizedAsync(unavailable));
        Assert.Contains(
            logs.Entries,
            entry => entry.Message.Contains(
                "не содержит имени.",
                StringComparison.Ordinal));
        Assert.DoesNotContain(
            logs.Entries,
            entry => entry.Message.Contains(
                OwnerEmail,
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Проверяет удаление недействительной cookie при чтении профиля.
    /// </summary>
    /// <returns>Задача проверки отказа аутентификации.</returns>
    [Fact]
    public async Task GetCurrentUser_InvalidSession_DeletesCookie()
    {
        // Обработчик аутентификации удаляет недействительную cookie до вызова запроса.
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        client.DefaultRequestHeaders.Add(
            "Cookie",
            "__Host-anonymizer.session=invalid");

        using HttpResponseMessage response = await client.GetAsync(
            ProfilePath,
            TestToken);
        await ReadUnauthorizedAsync(response);
        string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Equal(
            "__Host-anonymizer.session",
            SetCookieHeaderValue.Parse(header).Name.Value);
    }

    /// <summary>
    /// Не принимает даже действующую сессию при ручной передаче cookie по обычному HTTP.
    /// </summary>
    /// <returns>Задача проверки отказа без раскрытия данных и сохранения действующей сессии.</returns>
    [Fact]
    public async Task ProtectedReads_ValidCookieOverHttp_RejectsWithoutDeletingCookie()
    {
        UserDto owner = await SetupAsync();
        LoginResult.Authenticated login = await base.LoginAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient insecure = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://example.test"),
            HandleCookies = false
        });
        using HttpClient secure = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test"),
            HandleCookies = false
        });

        // Браузер не отправляет Secure-cookie по HTTP, но ручной клиент может её предъявить.
        string cookie = $"__Host-anonymizer.session={login.SessionToken}";
        insecure.DefaultRequestHeaders.Add(
            "Cookie",
            cookie);
        secure.DefaultRequestHeaders.Add(
            "Cookie",
            cookie);

        string[] paths =
        [
            ProfilePath,
            "/api/auth/sessions",
            $"/api/auth/users/{owner.Id}/sessions"
        ];

        foreach (string path in paths)
        {
            using HttpResponseMessage response = await insecure.GetAsync(
                path,
                TestToken);
            string body = await ReadUnauthorizedAsync(response);

            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.False(body.Contains(
                owner.Email,
                StringComparison.Ordinal));
            Assert.False(body.Contains(
                login.SessionToken,
                StringComparison.Ordinal));
        }

        // Отказ HTTP не отзывает сессию: с той же cookie защищённые маршруты работают по HTTPS.
        using HttpResponseMessage profile = await secure.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }

    /// <summary>
    /// Проверяет описание маршрутов текущей сессии без параметров владельца и тела команды.
    /// </summary>
    /// <returns>Задача проверки документа OpenAPI.</returns>
    [Fact]
    public async Task OpenApi_DescribesSessionEndpoints()
    {
        // Маршруты доступны независимо от подключения почтовых служб.
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development");
        using HttpClient client = CreateBrowser(host);
        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement paths = document.GetProperty("paths");

        JsonElement profile = paths.GetProperty(ProfilePath).GetProperty("get");
        Assert.Equal(
            "Identity.GetCurrentUser",
            profile.GetProperty("operationId").GetString());
        Assert.True(profile.GetProperty("responses").TryGetProperty(
            "200",
            out _));
        Assert.True(profile.GetProperty("responses").TryGetProperty(
            "401",
            out _));

        JsonElement logout = paths.GetProperty(LogoutPath).GetProperty("post");
        Assert.Equal(
            "Identity.Logout",
            logout.GetProperty("operationId").GetString());
        Assert.False(logout.TryGetProperty(
            "requestBody",
            out _));

        foreach (string status in new[] { "204", "401", "403", "409" })
        {
            Assert.True(logout.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }
    }

    /// <summary>
    /// Проверяет публичную ошибку запроса без действующей сессии.
    /// </summary>
    /// <param name="response">Ответ приложения.</param>
    /// <returns>Тело для сравнения разных причин отказа.</returns>
    private async Task<string> ReadUnauthorizedAsync(HttpResponseMessage response)
    {
        // Подробности состояния пользователя не должны попадать в ответ.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.unauthenticated",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));

        return problem.GetRawText();
    }

    /// <summary>
    /// Создаёт браузер с отдельным хранилищем cookie.
    /// </summary>
    /// <param name="host">Тестовый экземпляр приложения.</param>
    /// <returns>Клиент для запросов по HTTPS.</returns>
    private static HttpClient CreateBrowser(WebApiTestFactory host)
    {
        // Защищённые cookie передаются только по HTTPS.
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Выполняет вход владельца через настоящий маршрут приложения.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Задача сохранения сессии браузера.</returns>
    private async Task LoginAsync(HttpClient client)
    {
        // Заголовок анонимного запроса действует только до входа.
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/login");
        request.Headers.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));
        request.Content = JsonContent.Create(new { email = OwnerEmail, password = OwnerPassword });

        using HttpResponseMessage response = await client.SendAsync(
            request,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
    }

    /// <summary>
    /// Запрашивает выход из текущей сессии.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Ответ сервера на запрос выхода без тела.</returns>
    private async Task<HttpResponseMessage> LogoutAsync(HttpClient client)
    {
        // Получаем свежий токен для текущей личности.
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            LogoutPath);
        request.Headers.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));

        return await client.SendAsync(
            request,
            TestToken);
    }

    /// <summary>
    /// Получает токен защиты для текущего браузера.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Значение заголовка запроса.</returns>
    private async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        // Парная cookie сохраняется в клиенте автоматически.
        JsonElement body = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }
}

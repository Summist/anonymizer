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
/// Проверяет чтение и отзыв собственных сессий через HTTP.
/// </summary>
[Trait(
    "Category",
    "Integration")]
public sealed class OwnSessionEndpointTests : IdentityDatabaseTestBase
{
    private const string SessionsPath = "/api/auth/sessions";
    private const string LogoutOtherPath = "/api/auth/logout-other-sessions";
    private const string LogoutAllPath = "/api/auth/logout-all";
    private const string ProfilePath = "/api/auth/me";
    private const string CsrfHeader = "X-CSRF-TOKEN";
    private const string MemberEmail = "other@example.test";
    private const string MemberPassword = "another-user-password";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public OwnSessionEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и подключает службы Identity.
    }

    /// <summary>
    /// Возвращает только активные собственные сессии с открытыми полями устройств.
    /// </summary>
    /// <returns>Задача проверки состава и принадлежности списка.</returns>
    [Fact]
    public async Task GetMySessions_ReturnsOnlyOwnSessionsAndSafeFields()
    {
        UserDto owner = await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);
        using HttpClient foreign = CreateBrowser(host);

        await LoginBrowserAsync(first);
        await LoginBrowserAsync(second);
        await LoginBrowserAsync(
            foreign,
            MemberEmail,
            MemberPassword);

        // Доверенный владелец определяется по cookie, даже если в строке запроса указан другой пользователь.
        using HttpResponseMessage response = await first.GetAsync(
            $"{SessionsPath}?userId={member.Id}",
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        JsonElement list = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            2,
            list.GetArrayLength());

        JsonElement current = Assert.Single(
            list.EnumerateArray(),
            item => item.GetProperty("isCurrent").GetBoolean());
        JsonElement other = Assert.Single(
            list.EnumerateArray(),
            item => !item.GetProperty("isCurrent").GetBoolean());

        string[] fields =
        [
            "sessionId",
            "isCurrent",
            "createdAtUtc",
            "expiresAtUtc",
            "lastActivityAtUtc",
            "ipAddress",
            "userAgent"
        ];

        foreach (JsonElement item in list.EnumerateArray())
        {
            Assert.Equal(
                fields.OrderBy(field => field),
                item.EnumerateObject().Select(property => property.Name).OrderBy(field => field));
            Assert.NotEqual(
                Guid.Empty,
                item.GetProperty("sessionId").GetGuid());
            Assert.True(item.GetProperty("expiresAtUtc").GetDateTimeOffset() > item.GetProperty("createdAtUtc").GetDateTimeOffset());
        }

        // Идентификаторы принадлежат именно владельцу, а не другому зарегистрированному пользователю.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid[] ownedIds = await dbContext.Sessions
            .AsNoTracking()
            .Where(session => session.UserId == owner.Id)
            .Select(session => session.Id)
            .ToArrayAsync(TestToken);

        Assert.Contains(
            current.GetProperty("sessionId").GetGuid(),
            ownedIds);
        Assert.Contains(
            other.GetProperty("sessionId").GetGuid(),
            ownedIds);
    }

    /// <summary>
    /// Не различает чужую сессию и отсутствующую запись в публичном ответе.
    /// </summary>
    /// <returns>Задача проверки безопасного отказа и сохранения действующих сессий.</returns>
    [Fact]
    public async Task RevokeSession_MissingOrForeign_ReturnsSameNotFound()
    {
        await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient owner = CreateBrowser(host);
        using HttpClient foreign = CreateBrowser(host);

        await LoginBrowserAsync(owner);
        await LoginBrowserAsync(
            foreign,
            MemberEmail,
            MemberPassword);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid foreignId = await dbContext.Sessions
            .Where(session => session.UserId == member.Id)
            .Select(session => session.Id)
            .SingleAsync(TestToken);

        using HttpResponseMessage missing = await WriteAsync(
            owner,
            HttpMethod.Delete,
            $"{SessionsPath}/{Guid.NewGuid()}");
        using HttpResponseMessage forbidden = await WriteAsync(
            owner,
            HttpMethod.Delete,
            $"{SessionsPath}/{foreignId}");

        string expected = await ReadNotFoundAsync(missing);
        Assert.Equal(
            expected,
            await ReadNotFoundAsync(forbidden));

        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Отзывает выбранную собственную сессию и удаляет cookie только при отзыве текущей.
    /// </summary>
    /// <returns>Задача проверки двух независимых браузеров.</returns>
    [Fact]
    public async Task RevokeSession_DeletesCookieOnlyForCurrent()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);

        await LoginBrowserAsync(first);
        await LoginBrowserAsync(second);

        Guid currentId = await ReadCurrentIdAsync(first);
        Guid otherId = await ReadCurrentIdAsync(second);

        using HttpResponseMessage revokeOther = await WriteAsync(
            first,
            HttpMethod.Delete,
            $"{SessionsPath}/{otherId}");
        AssertNoContent(
            revokeOther,
            clearsCookie: false);

        await AssertProfileAsync(
            first,
            HttpStatusCode.OK);
        await AssertProfileAsync(
            second,
            HttpStatusCode.Unauthorized);

        using HttpResponseMessage revokeCurrent = await WriteAsync(
            first,
            HttpMethod.Delete,
            $"{SessionsPath}/{currentId}");
        AssertNoContent(
            revokeCurrent,
            clearsCookie: true);

        await AssertProfileAsync(
            first,
            HttpStatusCode.Unauthorized);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session[] rows = await dbContext.Sessions.AsNoTracking().ToArrayAsync(TestToken);

        Assert.Equal(
            2,
            rows.Length);
        Assert.All(
            rows,
            session => Assert.Equal(
                SessionRevocationReason.SelectedSession,
                session.RevocationReason));
    }

    /// <summary>
    /// Проверяет массовый отзыв остальных сессий, а затем всех, включая текущую.
    /// </summary>
    /// <returns>Задача проверки независимых сессий и причин отзыва.</returns>
    [Fact]
    public async Task LogoutOtherAndAll_PreserveThenClearCurrentCookie()
    {
        await SetupAsync();
        UserDto member = await RegisterMemberAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);
        using HttpClient foreign = CreateBrowser(host);

        await LoginBrowserAsync(first);
        await LoginBrowserAsync(second);
        await LoginBrowserAsync(
            foreign,
            MemberEmail,
            MemberPassword);

        using HttpResponseMessage others = await WriteAsync(
            first,
            HttpMethod.Post,
            LogoutOtherPath);
        AssertNoContent(
            others,
            clearsCookie: false);

        await AssertProfileAsync(
            first,
            HttpStatusCode.OK);
        await AssertProfileAsync(
            second,
            HttpStatusCode.Unauthorized);

        // Новый вход также должен завершиться при отзыве всех сессий.
        await LoginBrowserAsync(second);

        using HttpResponseMessage all = await WriteAsync(
            first,
            HttpMethod.Post,
            LogoutAllPath);
        AssertNoContent(
            all,
            clearsCookie: true);

        await AssertProfileAsync(
            first,
            HttpStatusCode.Unauthorized);
        await AssertProfileAsync(
            second,
            HttpStatusCode.Unauthorized);
        await AssertProfileAsync(
            foreign,
            HttpStatusCode.OK);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session[] rows = await dbContext.Sessions.AsNoTracking().ToArrayAsync(TestToken);

        Assert.Equal(
            1,
            rows.Count(session => session.RevocationReason == SessionRevocationReason.OtherSessions));
        Assert.Equal(
            2,
            rows.Count(session => session.RevocationReason == SessionRevocationReason.LogoutAll));
        Assert.Equal(
            member.Id,
            Assert.Single(
                rows,
                session => session.RevokedAtUtc is null).UserId);
    }

    /// <summary>
    /// Отклоняет запись без защиты от подделки запроса и операции анонимного браузера.
    /// </summary>
    /// <returns>Задача проверки фильтров без изменения хранилища.</returns>
    [Fact]
    public async Task OwnSessionEndpoints_RequireAuthenticationAndCsrf()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient anonymous = CreateBrowser(host);
        using HttpClient owner = CreateBrowser(host);

        await LoginBrowserAsync(owner);

        using HttpResponseMessage list = await anonymous.GetAsync(
            SessionsPath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            list.StatusCode);
        Assert.True(list.Headers.CacheControl?.NoStore);

        (HttpMethod Method, string Path)[] writes =
        [
            (HttpMethod.Delete, $"{SessionsPath}/{Guid.NewGuid()}"),
            (HttpMethod.Post, LogoutOtherPath),
            (HttpMethod.Post, LogoutAllPath)
        ];

        foreach ((HttpMethod method, string path) in writes)
        {
            using var request = new HttpRequestMessage(
                method,
                path);
            using HttpResponseMessage missingCsrf = await owner.SendAsync(
                request,
                TestToken);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                missingCsrf.StatusCode);
            Assert.True(missingCsrf.Headers.CacheControl?.NoStore);
            Assert.False(missingCsrf.Headers.Contains("Set-Cookie"));

            using HttpResponseMessage unauthenticated = await WriteAsync(
                anonymous,
                method,
                path);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                unauthenticated.StatusCode);
            Assert.True(unauthenticated.Headers.CacheControl?.NoStore);
        }

        await AssertProfileAsync(
            owner,
            HttpStatusCode.OK);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.RevokedAtUtc != null,
            TestToken));
    }

    /// <summary>
    /// Регистрирует и подтверждает обычного пользователя для проверки разграничения владельцев.
    /// </summary>
    /// <returns>Профиль другого пользователя.</returns>
    private async Task<UserDto> RegisterMemberAsync()
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var command = new RegisterCommand(
            MemberEmail,
            "other",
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
    /// Выполняет вход с действующим токеном защиты.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <param name="email">Адрес учётной записи.</param>
    /// <param name="password">Пароль учётной записи.</param>
    private async Task LoginBrowserAsync(
        HttpClient client,
        string email = OwnerEmail,
        string password = OwnerPassword)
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
    }

    /// <summary>
    /// Отправляет изменение сессий с новым токеном защиты.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <param name="method">Метод HTTP.</param>
    /// <param name="path">Маршрут операции.</param>
    /// <returns>Ответ сервера на запрос без тела.</returns>
    private async Task<HttpResponseMessage> WriteAsync(
        HttpClient client,
        HttpMethod method,
        string path)
    {
        using var request = new HttpRequestMessage(
            method,
            path);
        request.Headers.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));

        return await client.SendAsync(
            request,
            TestToken);
    }

    /// <summary>
    /// Получает токен для текущей личности браузера.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Значение заголовка запроса.</returns>
    private async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        JsonElement body = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }

    /// <summary>
    /// Возвращает идентификатор текущей сессии из собственного списка.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Идентификатор вызывающей сессии.</returns>
    private async Task<Guid> ReadCurrentIdAsync(HttpClient client)
    {
        JsonElement list = await client.GetFromJsonAsync<JsonElement>(
            SessionsPath,
            TestToken);

        return Assert.Single(
            list.EnumerateArray(),
            item => item.GetProperty("isCurrent").GetBoolean())
            .GetProperty("sessionId").GetGuid();
    }

    /// <summary>
    /// Проверяет доступность профиля в текущем браузере.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <param name="status">Ожидаемый код HTTP.</param>
    private async Task AssertProfileAsync(
        HttpClient client,
        HttpStatusCode status)
    {
        using HttpResponseMessage response = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            status,
            response.StatusCode);
    }

    /// <summary>
    /// Проверяет безопасное описание недоступной записи.
    /// </summary>
    /// <param name="response">Ответ сервера.</param>
    /// <returns>Тело для сравнения двух отказов.</returns>
    private async Task<string> ReadNotFoundAsync(HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);

        Assert.Equal(
            "identity.session_unavailable",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));

        return problem.GetRawText();
    }

    /// <summary>
    /// Проверяет пустой ответ отзыва и отсутствие или удаление cookie.
    /// </summary>
    /// <param name="response">Ответ сервера.</param>
    /// <param name="clearsCookie">Ожидаемое удаление cookie сессии.</param>
    private static void AssertNoContent(
        HttpResponseMessage response,
        bool clearsCookie)
    {
        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            clearsCookie,
            response.Headers.Contains("Set-Cookie"));

        if (clearsCookie)
        {
            string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
            var cookie = SetCookieHeaderValue.Parse(header);
            Assert.Equal(
                "__Host-anonymizer.session",
                cookie.Name.Value);
            Assert.True(cookie.Expires <= DateTimeOffset.UtcNow);
        }
    }

    /// <summary>
    /// Создаёт независимый браузер, принимающий защищённые cookie.
    /// </summary>
    /// <param name="host">Тестовый экземпляр приложения.</param>
    /// <returns>Клиент для запросов по HTTPS.</returns>
    private static HttpClient CreateBrowser(WebApiTestFactory host)
    {
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }
}

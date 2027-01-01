using System.Net;
using System.Text.Json;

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
/// Проверяет смену собственного пароля через HTTP и состояние серверных сессий на PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChangePasswordEndpointTests : IdentityDatabaseTestBase
{
    private const string Path = "/api/auth/change-password";
    private const string ProfilePath = "/api/auth/me";
    private const string CsrfHeader = "X-CSRF-TOKEN";
    private const string SessionCookieName = "__Host-anonymizer.session";
    private const string NewPassword = "replacement-test-password";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public ChangePasswordEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и подключает службы Identity.
    }

    /// <summary>
    /// Проверяет отказ запроса без токена защиты и сохранение действующей сессии.
    /// </summary>
    /// <returns>Задача проверки защиты изменяющего запроса.</returns>
    [Fact]
    public async Task ChangePassword_MissingCsrf_KeepsSessionActive()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        await LoginAsync(client);

        var passwords = new { currentPassword = OwnerPassword, newPassword = NewPassword };
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            passwords,
            TestToken);

        await AssertProblemAsync(
            response,
            HttpStatusCode.Forbidden,
            "identity.csrf_rejected");
        Assert.False(response.Headers.Contains("Set-Cookie"));

        using HttpResponseMessage profile = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }

    /// <summary>
    /// Проверяет необходимость действующей серверной сессии даже при верном токене защиты.
    /// </summary>
    /// <returns>Задача проверки безопасного отказа аутентификации.</returns>
    [Fact]
    public async Task ChangePassword_Anonymous_ReturnsUnauthorized()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        using HttpResponseMessage response = await ChangeAsync(
            client,
            OwnerPassword,
            NewPassword);

        await AssertProblemAsync(
            response,
            HttpStatusCode.Unauthorized,
            "identity.unauthenticated");
        Assert.False(response.Headers.Contains("Set-Cookie"));

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));
        Assert.False(await dbContext.OutboxMessages.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет, что некорректные поля отклоняются общим валидатором без выхода из сессии.
    /// </summary>
    /// <returns>Задача проверки ошибок входных данных.</returns>
    [Fact]
    public async Task ChangePassword_InvalidFields_ReturnsValidationWithoutCookieDeletion()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        await LoginAsync(client);

        using HttpResponseMessage response = await ChangeAsync(
            client,
            currentPassword: null,
            newPassword: "short");

        JsonElement problem = await AssertProblemAsync(
            response,
            HttpStatusCode.BadRequest,
            "pipeline.validation_failed");
        JsonElement errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty(
            "currentPassword",
            out _));
        Assert.True(errors.TryGetProperty(
            "newPassword",
            out _));
        Assert.False(response.Headers.Contains("Set-Cookie"));

        using HttpResponseMessage profile = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);
    }

    /// <summary>
    /// Проверяет единый отказ неверного пароля без раскрытия данных и отзыва сессии.
    /// </summary>
    /// <returns>Задача проверки отказа, журнала и состояния базы.</returns>
    [Fact]
    public async Task ChangePassword_WrongPassword_KeepsCookieAndDoesNotMutateAccount()
    {
        UserDto owner = await SetupAsync();
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = CreateBrowser(host);
        string token = await LoginAsync(client);

        const string wrongPassword = "wrong-current-password";
        using HttpResponseMessage response = await ChangeAsync(
            client,
            wrongPassword,
            NewPassword);

        JsonElement problem = await AssertProblemAsync(
            response,
            HttpStatusCode.Forbidden,
            "identity.password_change_denied");
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
        Assert.False(response.Headers.Contains("Set-Cookie"));

        string body = problem.GetRawText();
        AssertNoSecrets(
            body,
            wrongPassword,
            NewPassword,
            token);

        foreach (RecordingLoggerProvider.RecordedLogEntry entry in logs.Entries)
        {
            AssertNoSecrets(
                entry.Message,
                wrongPassword,
                NewPassword,
                token);
        }

        // Неудачная попытка не меняет ни сохранённый пароль, ни журнал сессий.
        using HttpResponseMessage profile = await client.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            profile.StatusCode);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session session = await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken);
        Assert.Equal(
            owner.Id,
            session.UserId);
        Assert.Null(session.RevokedAtUtc);
        Assert.False(await dbContext.OutboxMessages.AnyAsync(TestToken));

        using HttpClient fresh = CreateBrowser(host);
        await LoginAsync(fresh);
    }

    /// <summary>
    /// Проверяет успешную атомарную смену пароля, отзыв всех сессий и удаление cookie.
    /// </summary>
    /// <returns>Задача проверки входа с новым паролем и безопасных ответов.</returns>
    [Fact]
    public async Task ChangePassword_ValidPassword_RevokesAllSessionsAndClearsCookie()
    {
        UserDto owner = await SetupAsync();
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient first = CreateBrowser(host);
        using HttpClient second = CreateBrowser(host);
        string firstToken = await LoginAsync(first);
        string secondToken = await LoginAsync(second);
        Assert.NotEqual(
            firstToken,
            secondToken);

        using HttpResponseMessage response = await ChangeAsync(
            first,
            OwnerPassword,
            NewPassword);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestToken));
        Assert.True(response.Headers.CacheControl?.NoStore);

        string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var cookie = SetCookieHeaderValue.Parse(header);
        Assert.Equal(
            SessionCookieName,
            cookie.Name.Value);
        Assert.True(cookie.Expires <= DateTimeOffset.UtcNow);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(
            "/",
            cookie.Path.Value);
        Assert.Equal(
            SameSiteMode.Strict,
            cookie.SameSite);
        Assert.False(cookie.Domain.HasValue);

        using HttpResponseMessage firstProfile = await first.GetAsync(
            ProfilePath,
            TestToken);
        using HttpResponseMessage secondProfile = await second.GetAsync(
            ProfilePath,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            firstProfile.StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            secondProfile.StatusCode);

        // Сервер отозвал обе сессии, а не только удалил cookie инициатора.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session[] revoked = await dbContext.Sessions
            .AsNoTracking()
            .Where(session => session.UserId == owner.Id)
            .ToArrayAsync(TestToken);

        Assert.Equal(
            2,
            revoked.Length);

        foreach (Session session in revoked)
        {
            Assert.NotNull(session.RevokedAtUtc);
            Assert.Equal(
                SessionRevocationReason.PasswordChanged,
                session.RevocationReason);
            Assert.Equal(
                owner.Id,
                session.RevokedByUserId);
        }

        Assert.Single(await dbContext.OutboxMessages.AsNoTracking().ToArrayAsync(TestToken));

        // Новый вход должен принимать только новый пароль; токены и пароли не протоколируются.
        using HttpClient fresh = CreateBrowser(host);
        using HttpResponseMessage oldLogin = await PostLoginAsync(
            fresh,
            OwnerPassword);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            oldLogin.StatusCode);

        string newToken = await LoginAsync(
            fresh,
            NewPassword);

        foreach (RecordingLoggerProvider.RecordedLogEntry entry in logs.Entries)
        {
            AssertNoSecrets(
                entry.Message,
                OwnerPassword,
                NewPassword,
                firstToken,
                secondToken,
                newToken);
        }
    }

    /// <summary>
    /// Проверяет отдельный лимит смены пароля и описание HTTP-контракта.
    /// </summary>
    /// <returns>Задача проверки OpenAPI и ограничения частоты запросов.</returns>
    [Fact]
    public async Task ChangePassword_ExceedsLimit_DoesNotConsumeLoginQuota()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development");
        using HttpClient client = CreateBrowser(host);
        await LoginAsync(client);

        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement operation = document.GetProperty("paths").GetProperty(Path).GetProperty("post");
        Assert.Equal(
            "Identity.ChangePassword",
            operation.GetProperty("operationId").GetString());

        foreach (string status in new[] { "204", "400", "401", "403", "429" })
        {
            Assert.True(operation.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }

        // Отдельный счётчик исчерпываем запросами, которые не вычисляют хеша.
        for (int attempt = 0; attempt < 15; attempt++)
        {
            using HttpResponseMessage invalid = await ChangeAsync(
                client,
                currentPassword: "",
                newPassword: "");
            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);
        }

        using HttpResponseMessage limited = await ChangeAsync(
            client,
            OwnerPassword,
            NewPassword);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            limited.StatusCode);
        Assert.False(limited.Headers.Contains("Set-Cookie"));

        using HttpClient fresh = CreateBrowser(host);
        await LoginAsync(fresh);
    }

    /// <summary>
    /// Создаёт HTTPS-браузер с независимым хранилищем cookie.
    /// </summary>
    private static HttpClient CreateBrowser(WebApiTestFactory host)
    {
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Выполняет вход и возвращает токен только для проверки отсутствия утечек.
    /// </summary>
    private async Task<string> LoginAsync(
        HttpClient client,
        string password = OwnerPassword)
    {
        using HttpResponseMessage response = await PostLoginAsync(
            client,
            password);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        return SetCookieHeaderValue.Parse(header).Value.ToString();
    }

    /// <summary>
    /// Выполняет попытку входа с токеном защиты для текущего браузера.
    /// </summary>
    private Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string password)
    {
        return PostWithCsrfAsync(
            client,
            "/api/auth/login",
            new { email = OwnerEmail, password });
    }

    /// <summary>
    /// Передаёт оба пароля через JSON без нормализации.
    /// </summary>
    private Task<HttpResponseMessage> ChangeAsync(
        HttpClient client,
        string? currentPassword,
        string? newPassword)
    {
        return PostWithCsrfAsync(
            client,
            Path,
            new { currentPassword, newPassword });
    }

    /// <summary>
    /// Получает токен для текущей личности, затем отправляет изменяющий запрос.
    /// </summary>
    private async Task<HttpResponseMessage> PostWithCsrfAsync(
        HttpClient client,
        string path,
        object body)
    {
        JsonElement csrf = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);
        string token = Assert.IsType<string>(csrf.GetProperty("token").GetString());

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            path);
        request.Headers.Add(
            CsrfHeader,
            token);
        request.Content = JsonContent.Create(body);

        return await client.SendAsync(
            request,
            TestToken);
    }

    /// <summary>
    /// Проверяет публичную ошибку вместо внутренней причины отказа.
    /// </summary>
    private async Task<JsonElement> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Equal(
            status,
            response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            code,
            problem.GetProperty("code").GetString());

        return problem;
    }

    /// <summary>
    /// Проверяет отсутствие адреса, паролей и токенов в ответе или журнале.
    /// </summary>
    private static void AssertNoSecrets(
        string text,
        params string[] secrets)
    {
        Assert.DoesNotContain(
            OwnerEmail,
            text,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            OwnerPassword,
            text,
            StringComparison.Ordinal);

        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(
                secret,
                text,
                StringComparison.Ordinal);
        }
    }
}

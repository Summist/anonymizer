using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Sessions;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет вход через HTTP и выдачу серверной сессии на реальной базе PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LoginEndpointTests : IdentityDatabaseTestBase
{
    private const string Path = "/api/auth/login";
    private const string CsrfHeader = "X-CSRF-TOKEN";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария входа.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public LoginEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и подключает службы Identity.
    }

    /// <summary>
    /// Проверяет состав ответа, срок действия cookie и распознавание сессии при следующем запросе.
    /// </summary>
    /// <returns>Задача проверки входа и повторной аутентификации.</returns>
    [Fact]
    public async Task Login_ValidCredentials_IssuesSecureSessionCookie()
    {
        // Токен защиты получаем до входа, как это делает анонимный браузер.
        UserDto owner = await SetupAsync();
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = CreateBrowser(host);
        string csrf = await GetCsrfTokenAsync(client);
        client.DefaultRequestHeaders.Add(
            CsrfHeader,
            csrf);

        var credentials = new { email = OwnerEmail, password = OwnerPassword };
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            credentials,
            TestToken);

        // Клиент получает только три поля собственного профиля.
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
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

        // Срок cookie привязан к уже сохранённой сессии, точность заголовка — одна секунда.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Session session = await dbContext.Sessions.AsNoTracking().SingleAsync(TestToken);

        string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var cookie = SetCookieHeaderValue.Parse(header);
        Assert.Equal(
            "__Host-anonymizer.session",
            cookie.Name.Value);
        Assert.True(SessionTokenFormat.IsValid(cookie.Value.Value));
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(
            SameSiteMode.Strict,
            cookie.SameSite);
        Assert.Equal(
            "/",
            cookie.Path.Value);
        Assert.False(cookie.Domain.HasValue);
        Assert.Equal(
            session.ExpiresAtUtc.ToUnixTimeSeconds(),
            cookie.Expires?.ToUnixTimeSeconds());
        TimeSpan remaining = session.ExpiresAtUtc - DateTimeOffset.UtcNow;
        Assert.NotNull(cookie.MaxAge);
        Assert.InRange(
            cookie.MaxAge.Value,
            remaining - TimeSpan.FromSeconds(1),
            session.ExpiresAtUtc - session.CreatedAtUtc);

        // Полученная cookie меняет личность. Прежний анонимный токен запроса больше не подходит.
        using HttpResponseMessage replay = await client.PostAsJsonAsync(
            Path,
            credentials,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            replay.StatusCode);
        Assert.Equal(
            1,
            await dbContext.Sessions.CountAsync(TestToken));

        bool leaked = logs.Entries.Any(entry =>
            entry.Message.Contains(
                OwnerEmail,
                StringComparison.OrdinalIgnoreCase)
            || entry.Message.Contains(
                OwnerPassword,
                StringComparison.Ordinal)
            || entry.Message.Contains(
                cookie.Value.Value!,
                StringComparison.Ordinal));
        Assert.False(leaked);
    }

    /// <summary>
    /// Проверяет, что роль определяется учётной записью, а повторный вход создаёт новую сессию.
    /// </summary>
    /// <returns>Задача проверки входа обычного пользователя.</returns>
    [Fact]
    public async Task Login_MemberSignsInTwice_UsesStoredRoleAndIssuesNewSession()
    {
        // Регистрируем обычного пользователя через существующий конвейер.
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        const string password = "  member-password  ";
        var command = new RegisterCommand(
            "member@example.test",
            "member",
            password,
            "Анна",
            "Тестова");
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            command);
        UserDto member = Assert.IsType<UserDto>(result.Value);
        await ConfirmMemberEmailAsync(member.Id);

        // Лишние поля и заголовки не влияют на роль. Пробелы в пароле значимы.
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        client.DefaultRequestHeaders.Add(
            "X-Role",
            "Admin");
        var credentials = new { email = member.Email, password, role = "Admin" };
        string? previous = null;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            // После входа токен защиты получаем уже для текущей личности.
            string csrf = await GetCsrfTokenAsync(client);
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                Path)
            {
                Content = JsonContent.Create(credentials)
            };
            request.Headers.Add(
                CsrfHeader,
                csrf);

            using HttpResponseMessage response = await client.SendAsync(
                request,
                TestToken);
            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
            JsonElement profile = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
            Assert.Equal(
                member.Id,
                profile.GetProperty("id").GetGuid());
            Assert.Equal(
                "User",
                profile.GetProperty("role").GetString());

            string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
            string token = SetCookieHeaderValue.Parse(header).Value.ToString();
            Assert.True(SessionTokenFormat.IsValid(token));
            Assert.False(string.Equals(
                previous,
                token,
                StringComparison.Ordinal));
            previous = token;
        }

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.Equal(
            2,
            await dbContext.Sessions.CountAsync(
                session => session.UserId == member.Id,
                TestToken));
    }

    /// <summary>
    /// Обычный пользователь без подтверждённой почты не получает cookie или серверную сессию.
    /// </summary>
    [Fact]
    public async Task Login_UnconfirmedMember_RejectsWithoutSessionOrCookie()
    {
        await SetupAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        const string password = "member-test-password";
        var command = new RegisterCommand(
            "member@example.test",
            "member",
            password,
            "Анна",
            "Тестова");
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            command);
        UserDto member = Assert.IsType<UserDto>(result.Value);

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        client.DefaultRequestHeaders.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));

        string unknown = await ReadRejectionAsync(
            client,
            "unknown@example.test",
            password);
        string unconfirmed = await ReadRejectionAsync(
            client,
            member.Email,
            password);
        Assert.Equal(
            unknown,
            unconfirmed);

        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Users
            .Where(user => user.Id == member.Id)
            .Select(user => user.EmailConfirmed)
            .SingleAsync(TestToken));
        Assert.False(await dbContext.Sessions.AnyAsync(
            session => session.UserId == member.Id,
            TestToken));
    }

    /// <summary>
    /// Проверяет единый отказ для разных причин и отсутствие новых сессий.
    /// </summary>
    /// <returns>Задача проверки тела ответа, журналов и состояния базы.</returns>
    [Fact]
    public async Task Login_InvalidCredentials_HidesReasonAndDoesNotIssueCookie()
    {
        // Сравниваем ответы одного и того же приложения для разных причин отказа.
        await SetupAsync();
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = CreateBrowser(host);
        client.DefaultRequestHeaders.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));

        const string unknownEmail = "unknown@example.test";
        const string wrongPassword = "short";
        string missing = await ReadRejectionAsync(
            client,
            unknownEmail,
            OwnerPassword);
        string wrong = await ReadRejectionAsync(
            client,
            OwnerEmail,
            wrongPassword);
        Assert.Equal(
            missing,
            wrong);

        // Даже правильный пароль не даёт сессию после деактивации владельца.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User user = await dbContext.Users.SingleAsync(TestToken);
        user.Deactivate();
        await dbContext.SaveChangesAsync(TestToken);

        string disabled = await ReadRejectionAsync(
            client,
            OwnerEmail,
            OwnerPassword);
        Assert.Equal(
            missing,
            disabled);
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));

        // В журнал попадает внутренняя причина без значений из тела запроса.
        Assert.Contains(
            logs.Entries,
            entry => entry.Message.Contains(
                "Неверный пароль.",
                StringComparison.Ordinal));
        bool leaked = logs.Entries.Any(entry =>
            entry.Message.Contains(
                OwnerEmail,
                StringComparison.OrdinalIgnoreCase)
            || entry.Message.Contains(
                unknownEmail,
                StringComparison.OrdinalIgnoreCase)
            || entry.Message.Contains(
                OwnerPassword,
                StringComparison.Ordinal)
            || entry.Message.Contains(
                wrongPassword,
                StringComparison.Ordinal));
        Assert.False(leaked);
    }

    /// <summary>
    /// Проверяет последовательность проверки подлинности запроса и валидации полей.
    /// </summary>
    /// <returns>Задача проверки отказов до выпуска сессии.</returns>
    [Fact]
    public async Task Login_MissingCsrfOrInvalidFields_RejectsBeforeSessionCreation()
    {
        // Без защиты отклоняются даже верные учётные данные.
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);
        var credentials = new { email = OwnerEmail, password = OwnerPassword };

        using HttpResponseMessage forbidden = await client.PostAsJsonAsync(
            Path,
            credentials,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            forbidden.StatusCode);
        Assert.False(forbidden.Headers.Contains("Set-Cookie"));
        JsonElement csrf = await forbidden.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.csrf_rejected",
            csrf.GetProperty("code").GetString());

        // При действительной паре токенов ошибки полей возвращает общий конвейер.
        client.DefaultRequestHeaders.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));
        var invalid = new { email = "invalid", password = "" };
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            invalid,
            TestToken);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "pipeline.validation_failed",
            problem.GetProperty("code").GetString());
        Assert.Equal(
            2,
            problem.GetProperty("errors").EnumerateObject().Count());

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет ограничение частоты входа и описание маршрута без почтовых служб.
    /// </summary>
    /// <returns>Задача проверки кодов ответов и лимита запросов.</returns>
    [Fact]
    public async Task Login_ExceedsLimit_ReturnsTooManyRequests()
    {
        // Документ должен описывать все ответы, включая отказ проверки подлинности запроса.
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development");
        using HttpClient client = CreateBrowser(host);
        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement operation = document.GetProperty("paths").GetProperty(Path).GetProperty("post");
        Assert.Equal(
            "Identity.Login",
            operation.GetProperty("operationId").GetString());

        foreach (string status in new[] { "200", "400", "401", "403", "429" })
        {
            Assert.True(operation.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }

        // Проверка лимита не требует вычисления хеша пароля.
        client.DefaultRequestHeaders.Add(
            CsrfHeader,
            await GetCsrfTokenAsync(client));
        var invalid = new { email = "", password = "" };

        for (int attempt = 0; attempt < 15; attempt++)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                Path,
                invalid,
                TestToken);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        using HttpResponseMessage limited = await client.PostAsJsonAsync(
            Path,
            invalid,
            TestToken);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            limited.StatusCode);
        Assert.False(limited.Headers.Contains("Set-Cookie"));
        await GetCsrfTokenAsync(client);
    }

    /// <summary>
    /// Проверяет безопасное описание отказа и возвращает его для сравнения.
    /// </summary>
    /// <param name="client">Браузер с токеном запроса.</param>
    /// <param name="email">Адрес для проверки входа.</param>
    /// <param name="password">Тестовый пароль.</param>
    /// <returns>Одинаковое для всех отказов тело ответа.</returns>
    private async Task<string> ReadRejectionAsync(
        HttpClient client,
        string email,
        string password)
    {
        // Ответ не содержит причины отказа, перенаправления или cookie сессии.
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            new { email, password },
            TestToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.invalid_credentials",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));

        return problem.GetRawText();
    }

    /// <summary>
    /// Создаёт клиент, сохраняющий защищённые cookie между запросами.
    /// </summary>
    /// <param name="host">Приложение с изолированной базой.</param>
    /// <returns>Клиент для проверки входа по HTTPS.</returns>
    private static HttpClient CreateBrowser(WebApiTestFactory host)
    {
        // У каждого клиента свой набор cookie.
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Получает токен защиты от подделки запроса для текущей личности.
    /// </summary>
    /// <param name="client">Клиент, который выполнит вход.</param>
    /// <returns>Значение заголовка запроса.</returns>
    private async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        // Парную cookie сохраняет клиент.
        JsonElement body = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }
}

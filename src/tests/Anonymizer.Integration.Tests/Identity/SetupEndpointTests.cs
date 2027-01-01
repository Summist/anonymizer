using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет первичную настройку через HTTP с реальным хранилищем Identity.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SetupEndpointTests : IdentityDatabaseTestBase
{
    private const string Path = "/api/auth/setup";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария настройки.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public SetupEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
        // Базовый класс применяет миграции и создаёт одноразовый секрет.
    }

    /// <summary>
    /// Проверяет создание единственного администратора без автоматического входа.
    /// </summary>
    /// <returns>Задача проверки конкурирующих запросов, ответа и состояния базы.</returns>
    [Fact]
    public async Task Setup_ConcurrentRequests_CreatesOneAdministratorWithoutSession()
    {
        // Оба клиента используют один секрет, но получают собственные токены запроса.
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient first = CreateBrowser(app);
        using HttpClient second = CreateBrowser(app);
        await AddCsrfAsync(first);
        await AddCsrfAsync(second);

        Task<HttpResponseMessage> firstAttempt = first.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Task<HttpResponseMessage> secondAttempt = second.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        await Task.WhenAll(
            firstAttempt,
            secondAttempt);

        using HttpResponseMessage firstResponse = await firstAttempt;
        using HttpResponseMessage secondResponse = await secondAttempt;
        HttpResponseMessage[] responses = [firstResponse, secondResponse];
        HttpResponseMessage created = Assert.Single(
            responses,
            r => r.StatusCode == HttpStatusCode.Created);
        HttpResponseMessage conflict = Assert.Single(
            responses,
            r => r.StatusCode == HttpStatusCode.Conflict);

        // В ответе только открытые поля администратора. Пароль и секрет в журнал не попадают.
        Assert.True(created.Headers.CacheControl?.NoStore);
        Assert.All(
            responses,
            response => Assert.False(response.Headers.Contains("Set-Cookie")));
        JsonElement profile = await created.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            3,
            profile.EnumerateObject().Count());
        Assert.Equal(
            OwnerEmail,
            profile.GetProperty("email").GetString());
        Assert.Equal(
            "Admin",
            profile.GetProperty("role").GetString());

        JsonElement problem = await conflict.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.setup_already_completed",
            problem.GetProperty("code").GetString());
        Assert.DoesNotContain(
            logs.Entries,
            entry =>
            entry.Message.Contains(
                SetupSecret,
                StringComparison.Ordinal)
            || entry.Message.Contains(
                OwnerPassword,
                StringComparison.Ordinal)
            || entry.Message.Contains(
                OwnerEmail,
                StringComparison.OrdinalIgnoreCase));

        // Роль определяет сервер. Сессия появится только после отдельного входа.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Guid userId = await dbContext.Users.Select(user => user.Id).SingleAsync(TestToken);
        Assert.Equal(
            userId,
            profile.GetProperty("id").GetGuid());
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет, что без верного секрета нельзя определить состояние настройки.
    /// </summary>
    /// <returns>Задача сравнения отказов до и после создания владельца.</returns>
    [Fact]
    public async Task Setup_RejectedSecret_HidesInitializationState()
    {
        // Не используем настройки окружения даже для проверки отсутствующего секрета.
        await using var host = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> disabled = WithSecret(
            host,
            string.Empty);
        using HttpClient withoutConfiguration = CreateBrowser(disabled);
        await AddCsrfAsync(withoutConfiguration);
        string expected = await ReadSecretRejectionAsync(
            withoutConfiguration,
            SetupSecret);

        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        await AddCsrfAsync(client);
        string incorrect = System.Security.Cryptography.RandomNumberGenerator.GetHexString(64);

        Assert.Equal(
            expected,
            await ReadSecretRejectionAsync(
                client,
                incorrect));

        // Завершённую настройку можно отличить только после проверки секрета.
        using HttpResponseMessage created = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.Created,
            created.StatusCode);
        Assert.Equal(
            expected,
            await ReadSecretRejectionAsync(
                client,
                incorrect));
    }

    /// <summary>
    /// Отсутствующий или пробельный секрет отклоняется валидатором до проверки состояния настройки.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Setup_MissingSecret_ReturnsValidationErrorRegardlessOfState(string? secret)
    {
        await using var host = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        await AddCsrfAsync(client);

        string before = await ReadSecretValidationErrorAsync(
            client,
            secret);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Users.AnyAsync(TestToken));

        using HttpResponseMessage created = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.Created,
            created.StatusCode);

        string after = await ReadSecretValidationErrorAsync(
            client,
            secret);
        Assert.Equal(
            before,
            after);
        Assert.Equal(
            1,
            await dbContext.Users.CountAsync(TestToken));
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));
    }

    /// <summary>
    /// Отсутствующее JSON-поле секрета отклоняется общей валидацией.
    /// </summary>
    [Fact]
    public async Task Setup_OmittedSecret_ReturnsValidationError()
    {
        await using var host = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        await AddCsrfAsync(client);

        var account = new
        {
            email = OwnerEmail,
            username = "owner",
            password = OwnerPassword,
            firstName = "Иван",
            lastName = "Тестов"
        };
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            account,
            TestToken);
        await AssertSecretValidationAsync(response);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Users.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет защиту от подделки запроса и стандартную валидацию полей.
    /// </summary>
    /// <returns>Задача проверки отказов до создания пользователя.</returns>
    [Fact]
    public async Task Setup_MissingCsrfOrInvalidFields_DoesNotCreateUser()
    {
        // Даже правильный секрет не заменяет токен запроса.
        await using var host = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        using HttpResponseMessage missing = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            missing.StatusCode);
        JsonElement csrf = await missing.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.csrf_rejected",
            csrf.GetProperty("code").GetString());

        // Проверка профиля остаётся в конвейере команды.
        await AddCsrfAsync(client);
        var invalid = new { email = "invalid", setupSecret = SetupSecret };
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            invalid,
            TestToken);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "pipeline.validation_failed",
            problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty(
            "email",
            out _));
        Assert.False(problem.GetRawText().Contains(
            SetupSecret,
            StringComparison.Ordinal));

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await dbContext.Users.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет общий отказ при невозможности назначить администратора.
    /// </summary>
    /// <returns>Задача проверки отката и безопасного ответа.</returns>
    [Fact]
    public async Task Setup_AdminRoleMissing_RollsBackAndHidesReason()
    {
        // Воспроизводим нарушение конфигурации только в одноразовой базе теста.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Role role = await dbContext.Roles.SingleAsync(
            r => r.Name == nameof(UserRole.Admin),
            TestToken);
        dbContext.Roles.Remove(role);
        await dbContext.SaveChangesAsync(TestToken);

        await using var host = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        await AddCsrfAsync(client);

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.setup_failed",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
        Assert.False(await dbContext.Users.AnyAsync(TestToken));
    }

    /// <summary>
    /// Проверяет описание настройки и независимость её лимита от входа.
    /// </summary>
    /// <returns>Задача проверки документа и ограничения частоты запросов.</returns>
    [Fact]
    public async Task Setup_ExceedsLimit_DoesNotBlockLogin()
    {
        // Описание должно включать и защиту формы, и отказ после завершения настройки.
        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> app = WithSecret(
            host,
            SetupSecret);
        using HttpClient client = CreateBrowser(app);
        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement setup = document.GetProperty("paths").GetProperty(Path).GetProperty("post");
        Assert.Equal(
            "Identity.Setup",
            setup.GetProperty("operationId").GetString());

        foreach (string status in new[] { "201", "400", "403", "409", "429", "500" })
        {
            Assert.True(setup.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }

        // После исчерпания лимита владелец должен иметь возможность войти.
        await AddCsrfAsync(client);
        using HttpResponseMessage created = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.Created,
            created.StatusCode);

        for (int attempt = 1; attempt < 15; attempt++)
        {
            await ReadSecretRejectionAsync(
                client,
                "wrong-secret");
        }

        using HttpResponseMessage limited = await client.PostAsJsonAsync(
            Path,
            Account(SetupSecret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            limited.StatusCode);
        var credentials = new { email = OwnerEmail, password = OwnerPassword };
        using HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/auth/login",
            credentials,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            login.StatusCode);
    }

    /// <summary>
    /// Проверяет ошибку обязательного поля секрета без обращения к сервису настройки.
    /// </summary>
    private async Task<string> ReadSecretValidationErrorAsync(
        HttpClient client,
        string? secret)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            Account(secret),
            TestToken);

        return await AssertSecretValidationAsync(response);
    }

    /// <summary>
    /// Проверяет безопасное описание ошибки отсутствующего секрета.
    /// </summary>
    private async Task<string> AssertSecretValidationAsync(HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "pipeline.validation_failed",
            problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty(
            "setupSecret",
            out _));

        return problem.GetRawText();
    }

    /// <summary>
    /// Проверяет единый отказ для отклонённого секрета.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <param name="secret">Предъявленный секрет.</param>
    /// <returns>Тело ошибки для сравнения разных причин отказа.</returns>
    private async Task<string> ReadSecretRejectionAsync(
        HttpClient client,
        string? secret)
    {
        // Ни состояние базы, ни настройки сервера не должны попадать в ответ.
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Path,
            Account(secret),
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.invalid_setup_secret",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));

        return problem.GetRawText();
    }

    /// <summary>
    /// Подменяет настройку секрета только для тестового хоста.
    /// </summary>
    /// <param name="host">Исходная фабрика.</param>
    /// <param name="secret">Секрет настройки либо пустая строка для её отключения.</param>
    /// <returns>Фабрика с явным значением секрета.</returns>
    private static WebApplicationFactory<Program> WithSecret(
        WebApiTestFactory host,
        string secret)
    {
        // Используем только временное значение текущего теста.
        return host.WithWebHostBuilder(builder => builder.UseSetting(
            "Identity:SetupSecret",
            secret));
    }

    /// <summary>
    /// Создаёт запрос настройки с необязательным секретом.
    /// </summary>
    /// <param name="secret">Предъявленный секрет.</param>
    /// <returns>Тело запроса с попыткой передать роль извне.</returns>
    private static object Account(string? secret)
    {
        // Дополнительное поле роли не должно влиять на создание администратора.
        return new
        {
            email = OwnerEmail,
            username = "owner",
            password = OwnerPassword,
            firstName = "Иван",
            lastName = "Тестов",
            setupSecret = secret,
            role = "User"
        };
    }

    /// <summary>
    /// Создаёт клиент с собственным хранилищем cookie.
    /// </summary>
    /// <param name="app">Тестовое приложение.</param>
    /// <returns>Клиент для запросов по HTTPS.</returns>
    private static HttpClient CreateBrowser(WebApplicationFactory<Program> app)
    {
        // Парная cookie защиты доступна только по HTTPS.
        return app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Получает токен запроса в браузере до создания администратора.
    /// </summary>
    /// <param name="client">Браузер пользователя.</param>
    /// <returns>Задача установки заголовка защиты.</returns>
    private async Task AddCsrfAsync(HttpClient client)
    {
        // До отдельного входа браузер остаётся анонимным.
        JsonElement csrf = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            csrf.GetProperty("token").GetString());
    }
}

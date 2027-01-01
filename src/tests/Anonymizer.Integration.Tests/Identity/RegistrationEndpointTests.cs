using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет самостоятельную и административную регистрацию через HTTP.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RegistrationEndpointTests : IdentityDatabaseTestBase
{
    private const string RegisterPath = "/api/auth/register";
    private const string CreateUserPath = "/api/auth/users";
    private const string MemberEmail = "member@example.test";
    private const string MemberPassword = "member-test-password";

    /// <summary>
    /// Подготавливает отдельную базу для каждого сценария регистрации.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public RegistrationEndpointTests(PostgresDatabaseFixture fixture) : base(fixture)
    {
    }

    /// <summary>
    /// Самостоятельная регистрация недоступна до создания первого администратора.
    /// </summary>
    [Fact]
    public async Task Register_BeforeSetup_RejectsWithoutCreatingUser()
    {
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        using HttpResponseMessage response = await PostAsync(
            client,
            RegisterPath,
            Account());

        await AssertProblemAsync(
            response,
            HttpStatusCode.Conflict,
            "identity.setup_required");

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.False(await dbContext.Users.AnyAsync(TestToken));
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));
    }

    /// <summary>
    /// Самостоятельная регистрация не доверяет роли из запроса и не выдаёт сессию.
    /// </summary>
    [Fact]
    public async Task Register_ValidAccount_IgnoresRoleAndDoesNotSignInBeforeConfirmation()
    {
        await SetupAsync();

        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = CreateBrowser(host);

        // Даже явно предъявленная роль Admin не может повысить привилегии.
        using HttpResponseMessage response = await PostAsync(
            client,
            RegisterPath,
            Account(role: "Admin"));

        Guid memberId = await AssertCreatedAsync(
            response,
            MemberEmail,
            nameof(UserRole.User));

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        User member = await dbContext.Users.SingleAsync(
            user => user.Id == memberId,
            TestToken);

        string? assignedRole = await (
            from assignment in dbContext.UserRoles
            join role in dbContext.Roles on assignment.RoleId equals role.Id
            where assignment.UserId == memberId
            select role.Name).SingleAsync(TestToken);

        Assert.Equal(
            nameof(UserRole.User),
            assignedRole);
        Assert.False(member.EmailConfirmed);
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));

        // При выключенной доставке запись остаётся неподтверждённой, без события письма.
        Assert.False(await dbContext.OutboxMessages.AnyAsync(TestToken));

        using HttpResponseMessage blocked = await PostAsync(
            client,
            "/api/auth/login",
            new { email = MemberEmail, password = MemberPassword });

        await AssertProblemAsync(
            blocked,
            HttpStatusCode.Unauthorized,
            "identity.invalid_credentials");

        Assert.False(blocked.Headers.Contains("Set-Cookie"));
        Assert.False(await dbContext.Sessions.AnyAsync(TestToken));

        // Дубли нормализованного адреса и имени не раскрывают данные существующей записи.
        using HttpResponseMessage duplicate = await PostAsync(
            client,
            RegisterPath,
            Account(
                email: MemberEmail.ToUpperInvariant(),
                username: "another"));

        string problem = await AssertProblemAsync(
            duplicate,
            HttpStatusCode.Conflict,
            "identity.registration_conflict");

        Assert.DoesNotContain(
            MemberEmail,
            problem,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            MemberPassword,
            problem,
            StringComparison.Ordinal);

        Assert.Equal(
            2,
            await dbContext.Users.CountAsync(TestToken));
        Assert.DoesNotContain(
            logs.Entries,
            entry => entry.Message.Contains(
                MemberEmail,
                StringComparison.OrdinalIgnoreCase)
                || entry.Message.Contains(
                    MemberPassword,
                    StringComparison.Ordinal));
    }

    /// <summary>
    /// Защита CSRF и проверка полей отклоняют запрос до создания пользователя.
    /// </summary>
    [Theory]
    [InlineData(RegisterPath)]
    [InlineData(CreateUserPath)]
    public async Task CreateAccount_MissingCsrfOrInvalidFields_RejectsBeforeWriting(string path)
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        if (path == CreateUserPath)
        {
            await SignInAsync(
                client,
                OwnerEmail,
                OwnerPassword);
        }

        using HttpResponseMessage missingCsrf = await client.PostAsJsonAsync(
            path,
            Account(),
            TestToken);

        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.Forbidden,
            "identity.csrf_rejected");

        using HttpResponseMessage invalid = await PostAsync(
            client,
            path,
            new { email = "invalid", role = "User" });

        await AssertProblemAsync(
            invalid,
            HttpStatusCode.BadRequest,
            "pipeline.validation_failed");

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(
            1,
            await dbContext.Users.CountAsync(TestToken));
    }

    /// <summary>
    /// Административное создание требует доверенной личности и разрешения администратора.
    /// </summary>
    [Fact]
    public async Task CreateUser_AnonymousAndOrdinaryUser_AreRejected()
    {
        await SetupAsync();
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient anonymous = CreateBrowser(host);

        using HttpResponseMessage anonymousResponse = await PostAsync(
            anonymous,
            CreateUserPath,
            Account(role: "Admin"));

        await AssertProblemAsync(
            anonymousResponse,
            HttpStatusCode.Unauthorized,
            "identity.unauthenticated");

        using HttpResponseMessage registration = await PostAsync(
            anonymous,
            RegisterPath,
            Account());
        Guid memberId = await AssertCreatedAsync(
            registration,
            MemberEmail,
            nameof(UserRole.User));

        // Подготавливаем подтверждённую почту: доставка писем проверяется отдельным срезом.
        await ConfirmMemberEmailAsync(memberId);

        await SignInAsync(
            anonymous,
            MemberEmail,
            MemberPassword);

        anonymous.DefaultRequestHeaders.Add(
            "X-Role",
            "Admin");

        using HttpResponseMessage ordinaryResponse = await PostAsync(
            anonymous,
            CreateUserPath,
            Account(
                email: "other@example.test",
                username: "other",
                role: "Admin"));

        await AssertProblemAsync(
            ordinaryResponse,
            HttpStatusCode.Forbidden,
            "pipeline.forbidden");

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(
            2,
            await dbContext.Users.CountAsync(TestToken));
    }

    /// <summary>
    /// Действующий администратор создаёт пользователя с канонической ролью, без выдачи новой cookie.
    /// </summary>
    [Theory]
    [InlineData("User")]
    [InlineData("Admin")]
    public async Task CreateUser_Administrator_CreatesRequestedRoleWithoutNewSession(string role)
    {
        await SetupAsync();

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        await SignInAsync(
            client,
            OwnerEmail,
            OwnerPassword);

        using HttpResponseMessage response = await PostAsync(
            client,
            CreateUserPath,
            Account(role: role));

        Guid memberId = await AssertCreatedAsync(
            response,
            MemberEmail,
            role);

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        string? assignedRole = await (
            from assignment in dbContext.UserRoles
            join item in dbContext.Roles on assignment.RoleId equals item.Id
            where assignment.UserId == memberId
            select item.Name).SingleAsync(TestToken);

        Assert.Equal(
            role,
            assignedRole);
        Assert.Equal(
            1,
            await dbContext.Sessions.CountAsync(TestToken));

        using HttpResponseMessage duplicate = await PostAsync(
            client,
            CreateUserPath,
            Account(
                email: "other@example.test",
                username: "member",
                role: role));

        await AssertProblemAsync(
            duplicate,
            HttpStatusCode.Conflict,
            "identity.registration_conflict");

        Assert.Equal(
            2,
            await dbContext.Users.CountAsync(TestToken));
    }

    /// <summary>
    /// Роль должна быть строкой, совпадающей с точным системным именем.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("admin")]
    [InlineData("1")]
    [InlineData("Root")]
    public async Task CreateUser_InvalidRole_ReturnsValidationFailure(string? role)
    {
        await SetupAsync();

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        await SignInAsync(
            client,
            OwnerEmail,
            OwnerPassword);

        using HttpResponseMessage response = await PostAsync(
            client,
            CreateUserPath,
            Account(role: role));

        string body = await AssertProblemAsync(
            response,
            HttpStatusCode.BadRequest,
            "pipeline.validation_failed");

        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(
            "role",
            out _));

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(
            1,
            await dbContext.Users.CountAsync(TestToken));
    }

    /// <summary>
    /// При недоступной системной роли обе операции скрывают детали и откатывают запись.
    /// </summary>
    [Theory]
    [InlineData(RegisterPath)]
    [InlineData(CreateUserPath)]
    public async Task CreateAccount_UnavailableRole_ReturnsSafeServerError(string path)
    {
        await SetupAsync();

        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Role role = await dbContext.Roles.SingleAsync(
            item => item.Name == nameof(UserRole.User),
            TestToken);

        dbContext.Roles.Remove(role);
        await dbContext.SaveChangesAsync(TestToken);

        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = CreateBrowser(host);

        if (path == CreateUserPath)
        {
            await SignInAsync(
                client,
                OwnerEmail,
                OwnerPassword);
        }

        using HttpResponseMessage response = await PostAsync(
            client,
            path,
            Account(role: "User"));

        await AssertProblemAsync(
            response,
            HttpStatusCode.InternalServerError,
            "identity.registration_failed");

        Assert.Equal(
            1,
            await dbContext.Users.CountAsync(TestToken));
        Assert.Equal(
            1,
            await dbContext.UserRoles.CountAsync(TestToken));
    }

    /// <summary>
    /// Лимит самостоятельной регистрации не расходует попытки входа.
    /// </summary>
    [Fact]
    public async Task Register_ExceedsLimit_DoesNotBlockLogin()
    {
        await SetupAsync();

        await using var host = new WebApiTestFactory(
            ConnectionString,
            "Development");
        using HttpClient client = CreateBrowser(host);

        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement register = document.GetProperty("paths").GetProperty(RegisterPath).GetProperty("post");
        JsonElement createUser = document.GetProperty("paths").GetProperty(CreateUserPath).GetProperty("post");

        Assert.Equal(
            "Identity.Register",
            register.GetProperty("operationId").GetString());
        Assert.Equal(
            "Identity.CreateUser",
            createUser.GetProperty("operationId").GetString());

        foreach (string status in new[] { "201", "400", "403", "409", "429", "500" })
        {
            Assert.True(register.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }

        foreach (string status in new[] { "201", "400", "401", "403", "409", "500" })
        {
            Assert.True(createUser.GetProperty("responses").TryGetProperty(
                status,
                out _));
        }

        for (int attempt = 0; attempt < 15; attempt++)
        {
            using HttpResponseMessage invalid = await PostAsync(
                client,
                RegisterPath,
                new { email = "invalid" });

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);
        }

        using HttpResponseMessage limited = await PostAsync(
            client,
            RegisterPath,
            Account());

        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            limited.StatusCode);

        await SignInAsync(
            client,
            OwnerEmail,
            OwnerPassword);
    }

    /// <summary>
    /// Создаёт синтетические данные запроса, включая недоверенное поле роли.
    /// </summary>
    private static object Account(
        string email = MemberEmail,
        string username = "member",
        string? role = "User")
    {
        return new
        {
            email,
            username,
            password = MemberPassword,
            firstName = "Анна",
            lastName = "Тестова",
            role
        };
    }

    /// <summary>
    /// Создаёт браузер с отдельным хранилищем защищённых cookie.
    /// </summary>
    private static HttpClient CreateBrowser(WebApplicationFactory<Program> host)
    {
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Отправляет изменяющий запрос со свежим токеном текущей личности.
    /// </summary>
    private async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string path,
        object body)
    {
        JsonElement csrf = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            path)
        {
            Content = JsonContent.Create(body)
        };

        request.Headers.Add(
            "X-CSRF-TOKEN",
            csrf.GetProperty("token").GetString());

        return await client.SendAsync(
            request,
            TestToken);
    }

    /// <summary>
    /// Выполняет HTTP-вход без прямой подстановки удостоверяющих данных сессии.
    /// </summary>
    private async Task SignInAsync(
        HttpClient client,
        string email,
        string password)
    {
        using HttpResponseMessage response = await PostAsync(
            client,
            "/api/auth/login",
            new { email, password });

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        Assert.True(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// Проверяет минимальный профиль созданного пользователя без токена и cookie.
    /// </summary>
    private async Task<Guid> AssertCreatedAsync(
        HttpResponseMessage response,
        string email,
        string role)
    {
        Assert.Equal(
            HttpStatusCode.Created,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        JsonElement profile = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);

        Assert.Equal(
            3,
            profile.EnumerateObject().Count());
        Assert.Equal(
            email,
            profile.GetProperty("email").GetString());
        Assert.Equal(
            role,
            profile.GetProperty("role").GetString());

        return profile.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Проверяет безопасное описание ошибки без внутренних деталей.
    /// </summary>
    private async Task<string> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        Assert.Equal(
            expectedStatus,
            response.StatusCode);

        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);

        Assert.Equal(
            expectedCode,
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));

        return problem.GetRawText();
    }
}

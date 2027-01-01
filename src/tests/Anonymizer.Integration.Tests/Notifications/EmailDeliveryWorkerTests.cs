using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json;

using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;
using Anonymizer.Integration.Tests.Identity;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;
using Anonymizer.Notifications.Infrastructure.Persistence;
using Anonymizer.Notifications.Infrastructure.Workers;

using DotNet.Testcontainers.Containers;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет фоновые службы в настоящей конфигурации веб-хоста.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Identity Outbox Worker")]
public sealed class EmailDeliveryWorkerTests : IdentityDatabaseTestBase, IClassFixture<EmailDeliveryWorkerTests.MailServer>
{
    /// <summary>
    /// Почтовый сервер для проверки фактической доставки.
    /// </summary>
    private readonly MailServer _mail;

    /// <summary>
    /// Создаёт изолированный сценарий интеграционного тестирования.
    /// </summary>
    /// <param name="fixture">Изолированный сервер базы данных.</param>
    /// <param name="mail">Тестовый почтовый сервер.</param>
    public EmailDeliveryWorkerTests(
        PostgresDatabaseFixture fixture,
        MailServer mail)
        : base(fixture)
    {
        ArgumentNullException.ThrowIfNull(mail);

        _mail = mail;
    }

    /// <summary>
    /// При выключенной доставке хост не требует настройки почты и не обрабатывает события.
    /// </summary>
    /// <returns>Задача проверки регистрации.</returns>
    [Fact]
    public async Task Host_DisabledByDefault_DoesNotStartDelivery()
    {
        // База теста не содержит схемы уведомлений.
        await using var host = new WebApiTestFactory(ConnectionString);

        Assert.Null(host.Services.GetService<IEmailSender>());
        Assert.Null(host.Services.GetService<IDbContextFactory<NotificationsDbContext>>());

        // Проверка сессий и публикация событий нужны Identity даже при выключенной доставке.
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetService<ISessionValidator>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventSerializer>());
    }

    /// <summary>
    /// Проверяет доступность страниц и команд только при включённой доставке с публичным адресом.
    /// </summary>
    /// <param name="enabled">Включена ли доставка писем.</param>
    /// <param name="origin">Публичный адрес приложения.</param>
    /// <returns>Задача проверки маршрутов и их описания в OpenAPI.</returns>
    [Theory]
    [InlineData(false, "https://example.test")]
    [InlineData(true, null)]
    [InlineData(true, "https://example.test")]
    public async Task Host_EmailActions_RegistersRoutesOnceWhenConfigured(
        bool enabled,
        string? origin)
    {
        // Запущенным службам нужна схема почтовой очереди даже без запросов к формам.
        if (enabled)
        {
            var services = new ServiceCollection();
            services.AddNotificationsModule(ConnectionString);
            await using ServiceProvider provider = services.BuildServiceProvider();
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await dbContext.Database.MigrateAsync(TestToken);
        }

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> host = enabled
            ? CreateHost(
                factory,
                origin)
            : factory.WithWebHostBuilder(builder => builder.UseSetting(
                "Notifications:PublicOrigin",
                origin));

        using HttpClient client = host.CreateClient();
        JsonElement document = await client.GetFromJsonAsync<JsonElement>(
            "/openapi/v1.json",
            TestToken);
        JsonElement paths = document.GetProperty("paths");

        // Все основные операции, включая токен запроса, доступны при любой настройке почты.
        EndpointDataSource source = host.Services.GetRequiredService<EndpointDataSource>();
        AssertIdentityOperations(
            paths,
            source);

        // Проверяем фактические маршруты отдельно от документа, где дубликаты могут быть скрыты.
        RouteEndpoint[] routes = source.Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith(
                "/account/",
                StringComparison.Ordinal) == true)
            .ToArray();

        if (!enabled || origin is null)
        {
            Assert.Empty(routes);
            Assert.DoesNotContain(
                paths.EnumerateObject(),
                path => path.Name.StartsWith(
                    "/account/",
                    StringComparison.Ordinal));

            return;
        }

        // Две страницы и четыре команды. Для каждого действия проверяем публичное имя и код успеха.
        Assert.Equal(
            6,
            routes.Length);
        Assert.True(paths.GetProperty("/account/confirm-email").TryGetProperty(
            "get",
            out _));
        Assert.True(paths.GetProperty("/account/reset-password").TryGetProperty(
            "get",
            out _));

        AssertEmailOperation(
            paths,
            "/account/confirm-email/request",
            "Identity.RequestEmailConfirmation",
            "202");
        AssertEmailOperation(
            paths,
            "/account/confirm-email",
            "Identity.ConfirmEmail",
            "204");
        AssertEmailOperation(
            paths,
            "/account/reset-password/request",
            "Identity.RequestPasswordReset",
            "202");
        AssertEmailOperation(
            paths,
            "/account/reset-password",
            "Identity.ResetPassword",
            "204");

        // Обе страницы должны получить токен и передать его в заголовке команды.
        foreach (string path in new[] { "/account/confirm-email", "/account/reset-password" })
        {
            string page = await client.GetStringAsync(
                path,
                TestToken);
            Assert.Contains(
                "/api/auth/csrf",
                page,
                StringComparison.Ordinal);
            Assert.Contains(
                "X-CSRF-TOKEN",
                page,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Сверяет полный набор основных HTTP-операций Identity и их описания независимо от настройки почты.
    /// </summary>
    /// <param name="paths">Описание маршрутов приложения.</param>
    /// <param name="source">Фактически зарегистрированные маршруты.</param>
    private static void AssertIdentityOperations(
        JsonElement paths,
        EndpointDataSource source)
    {
        (string Path, string Method, string Name, string Success, string? RatePolicy)[] expected =
        [
            ("/api/auth/csrf", "get", "Identity.GetCsrfToken", "200", null),
            ("/api/auth/setup", "post", "Identity.Setup", "201", "identity-setup"),
            ("/api/auth/register", "post", "Identity.Register", "201", "identity-register"),
            ("/api/auth/users", "post", "Identity.CreateUser", "201", null),
            ("/api/auth/login", "post", "Identity.Login", "200", "identity-login"),
            ("/api/auth/me", "get", "Identity.GetCurrentUser", "200", null),
            ("/api/auth/change-password", "post", "Identity.ChangePassword", "204", "identity-change-password"),
            ("/api/auth/sessions", "get", "Identity.GetMySessions", "200", null),
            ("/api/auth/sessions/{sessionId}", "delete", "Identity.RevokeSession", "204", null),
            ("/api/auth/logout", "post", "Identity.Logout", "204", null),
            ("/api/auth/logout-other-sessions", "post", "Identity.LogoutOtherSessions", "204", null),
            ("/api/auth/logout-all", "post", "Identity.LogoutAll", "204", null),
            ("/api/auth/users/{userId}/sessions", "get", "Identity.GetUserSessions", "200", null),
            ("/api/auth/users/{userId}/sessions/{sessionId}", "delete", "Identity.RevokeUserSession", "204", null),
            ("/api/auth/users/{userId}/sessions", "delete", "Identity.RevokeUserSessions", "204", null)
        ];

        // Четырнадцать основных сценариев и выдача токена запроса регистрируются ровно по одному разу.
        RouteEndpoint[] routes = source.Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith(
                "/api/auth/",
                StringComparison.Ordinal) == true)
            .ToArray();
        Assert.Equal(
            expected.Length,
            routes.Length);

        int described = paths.EnumerateObject()
            .Where(path => path.Name.StartsWith(
                "/api/auth/",
                StringComparison.Ordinal))
            .SelectMany(path => path.Value.EnumerateObject())
            .Count(operation => operation.Name is "get" or "post" or "delete" or "put" or "patch" or "head" or "options" or "trace");
        Assert.Equal(
            expected.Length,
            described);

        foreach ((string path, string method, string name, string success, string? ratePolicy) in expected)
        {
            // Ограничения GUID остаются в реальном маршруте, а OpenAPI использует имена параметров.
            string routePattern = path
                .Replace("{userId}", "{userId:guid}", StringComparison.Ordinal)
                .Replace("{sessionId}", "{sessionId:guid}", StringComparison.Ordinal);
            RouteEndpoint route = Assert.Single(
                routes,
                endpoint => endpoint.RoutePattern.RawText == routePattern
                    && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(
                        method,
                        StringComparer.OrdinalIgnoreCase) == true);
            Assert.Equal(
                name,
                route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
            Assert.Equal(
                ratePolicy,
                route.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);

            JsonElement operation = paths.GetProperty(path).GetProperty(method);
            Assert.Equal(
                name,
                operation.GetProperty("operationId").GetString());

            JsonElement responses = operation.GetProperty("responses");
            Assert.True(responses.TryGetProperty(
                success,
                out _));

            // Изменяющие запросы документируют защитный заголовок, чувствительные операции — отдельный лимит.
            if (method != "get")
            {
                Assert.Contains(
                    "X-CSRF-TOKEN",
                    operation.GetProperty("description").GetString(),
                    StringComparison.Ordinal);
                Assert.True(responses.TryGetProperty(
                    "403",
                    out _));
            }

            Assert.Equal(
                ratePolicy is not null,
                responses.TryGetProperty(
                    "429",
                    out _));
        }
    }

    /// <summary>
    /// Сверяет имя команды и набор ответов почтовой формы в документе OpenAPI.
    /// </summary>
    /// <param name="paths">Описание маршрутов приложения.</param>
    /// <param name="path">Путь команды.</param>
    /// <param name="name">Имя операции.</param>
    /// <param name="success">Код успешного ответа.</param>
    private static void AssertEmailOperation(
        JsonElement paths,
        string path,
        string name,
        string success)
    {
        // У всех четырёх команд одинаковые отказы при ошибке ввода и превышении лимита.
        JsonElement operation = paths.GetProperty(path).GetProperty("post");
        Assert.Equal(
            name,
            operation.GetProperty("operationId").GetString());

        JsonElement responses = operation.GetProperty("responses");
        Assert.True(responses.TryGetProperty(
            success,
            out _));
        Assert.True(responses.TryGetProperty(
            "400",
            out _));
        Assert.True(responses.TryGetProperty(
            "403",
            out _));
        Assert.True(responses.TryGetProperty(
            "429",
            out _));
    }

    /// <summary>
    /// Хост передаёт сроки хранения в службу только при явном включении очистки.
    /// </summary>
    /// <returns>Задача проверки настроек хоста.</returns>
    [Fact]
    public async Task Host_CleanupEnabled_RegistersConfiguredWorker()
    {
        // До запуска служб применяем миграции в изолированной базе.
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(TestToken);

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> delivery = CreateHost(factory);
        await using WebApplicationFactory<Program> host = delivery.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "Notifications:Cleanup:Enabled",
                "true");
            builder.UseSetting(
                "Notifications:Cleanup:SentRetentionDays",
                "14");
        });

        Assert.Single(host.Services.GetServices<IHostedService>().OfType<EmailCleanupWorker>());
        Assert.Equal(
            14,
            host.Services.GetRequiredService<EmailCleanupOptions>().SentRetentionDays);
    }

    /// <summary>
    /// Фоновые службы доставляют одно событие из исходящей очереди до почтового сервера.
    /// </summary>
    /// <returns>Задача проверки принятого письма и обеих очередей.</returns>
    [Fact]
    public async Task Host_Enabled_DeliversPasswordChangedAndPersistsSuccess()
    {
        // Смену пароля выполняем до запуска обработчиков.
        UserDto user = await SetupAsync();
        await using AsyncServiceScope identityScope = Services.CreateAsyncScope();
        IdentityDbContext identityDbContext = identityScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await identityDbContext.Database.ExecuteSqlAsync(
            $"UPDATE identity.users SET email_confirmed = true WHERE id = {user.Id}",
            TestToken);
        await ChangeOwnerPasswordAsync();

        // Миграции применяются отдельно от запуска приложения.
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope verification = provider.CreateAsyncScope();
        NotificationsDbContext notificationsDbContext = verification.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await notificationsDbContext.Database.MigrateAsync(TestToken);

        // Подписываемся до первого опроса очереди.
        var measurements = new ConcurrentQueue<EmailMeasurement>();
        using MeterListener listener = EmailMeasurement.Subscribe(measurements);

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> host = CreateHost(factory);

        Assert.NotNull(host.Services.GetService<IEmailSender>());
        Assert.Empty(host.Services.GetServices<IHostedService>().OfType<EmailCleanupWorker>());

        // Ждём фактическую фиксацию результата, а не произвольное время запуска службы.
        while (!await notificationsDbContext.EmailMessages.AnyAsync(
            item => item.Status == EmailMessageStatus.Sent,
            TestToken))
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(100),
                TestToken);
        }

        EmailMessage stored = await notificationsDbContext.EmailMessages.AsNoTracking().SingleAsync(TestToken);
        Assert.Equal(
            1,
            stored.AttemptCount);
        Assert.Null(stored.LeaseId);
        Assert.NotNull(stored.CompletedAtUtc);
        Assert.NotNull((await identityDbContext.OutboxMessages.AsNoTracking().SingleAsync(TestToken)).ProcessedAtUtc);
        Assert.Single(await notificationsDbContext.InboxMessages.AsNoTracking().ToListAsync(TestToken));

        using JsonDocument document = await SmtpEmailSenderTests.ReadLatestAsync(
            _mail.Container,
            TestToken);
        JsonElement message = document.RootElement;
        Assert.Equal(
            $"{stored.Id:N}@example.test",
            message.GetProperty("MessageID").GetString());
        Assert.Equal(
            OwnerEmail,
            message.GetProperty("To")[0].GetProperty("Address").GetString());
        Assert.Equal(
            "Пароль изменён",
            message.GetProperty("Subject").GetString());
        Assert.Contains(
            "Иван",
            message.GetProperty("HTML").GetString(),
            StringComparison.Ordinal);

        // Дожидаемся завершения обработки после фиксации результата в базе.
        await host.DisposeAsync();
        const string prefix = "notifications.email.";
        EmailMeasurement attempt = Assert.Single(
            measurements,
            item => item.Name == prefix + "attempts");
        EmailMeasurement duration = Assert.Single(
            measurements,
            item => item.Name == prefix + "attempt.duration");
        Assert.Equal(
            1,
            attempt.Value);
        Assert.True(duration.Value >= 0);

        var outcome = new KeyValuePair<string, object?>(
            "outcome",
            "sent");
        Assert.Equal(
            outcome,
            Assert.Single(attempt.Tags));
        Assert.Equal(
            outcome,
            Assert.Single(duration.Tags));

        // Первый снимок может предшествовать постановке письма в очередь.
        foreach (string gauge in new[] { "pending", "oldest.age", "ready", "leased" })
        {
            Assert.Contains(
                measurements,
                item =>
                item.Name == prefix + gauge && item.Value >= 0 && item.Tags.Length == 0);
        }
    }

    /// <summary>
    /// После регистрации письмо приходит новому пользователю без ручного запроса.
    /// </summary>
    /// <returns>Задача проверки доставки и погашения ссылки.</returns>
    [Fact]
    public async Task Host_Register_DeliversConfirmationToNewUser()
    {
        // Готовим базу до запуска фоновых обработчиков.
        await SetupAsync();
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope verification = provider.CreateAsyncScope();
        NotificationsDbContext notificationsDbContext = verification.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await notificationsDbContext.Database.MigrateAsync(TestToken);

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> host = CreateHost(
            factory,
            "https://example.test");
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();

        // Используем конвейер хоста, чтобы проверить реальную регистрацию зависимостей.
        var register = new RegisterCommand(
            "member@example.test",
            "member",
            "member-test-password",
            "Анна",
            "Тестова");
        RegisterResult result = await SendAsync<RegisterCommand, RegisterResult>(
            scope.ServiceProvider,
            register);
        UserDto member = Assert.IsType<UserDto>(result.Value);

        const string path = "/account/confirm-email";
        string token = await ReadTokenAsync(
            notificationsDbContext,
            path,
            1,
            register.Email);

        // Подтверждаем адрес по ссылке из письма и читаем зафиксированное состояние.
        using HttpClient client = CreateBrowser(host);

        // Отказ проверки не должен расходовать действительную ссылку из письма.
        using HttpResponseMessage rejected = await client.PostAsJsonAsync(
            path,
            new { token },
            TestToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            rejected.StatusCode);

        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            await GetCsrfTokenAsync(client));
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            path,
            new { token },
            TestToken);
        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        IdentityDbContext identityDbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.Equal(
            member.Id,
            await identityDbContext.Users.Where(user => user.EmailConfirmed)
            .Select(user => user.Id).SingleAsync(TestToken));
        Assert.False(await identityDbContext.UserTokens.AnyAsync(TestToken));
        Assert.Single(await notificationsDbContext.EmailMessages.AsNoTracking().ToListAsync(TestToken));
    }

    /// <summary>
    /// Другой экземпляр с тем же каталогом принимает ранее отправленную ссылку ровно один раз.
    /// </summary>
    /// <returns>Задача проверки ссылки из почтового сервера после перезапуска.</returns>
    [Fact]
    public async Task Host_Restart_ConsumesExistingConfirmationOnce()
    {
        // Подготавливаем общие данные и отдельный каталог для двух запусков.
        await SetupAsync();
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(TestToken);

        DirectoryInfo directory = Directory.CreateTempSubdirectory("anonymizer-confirmation-");

        try
        {
            const string path = "/account/confirm-email";
            const string origin = "https://example.test";
            string token;
            await using (var factory = new WebApiTestFactory(
                ConnectionString,
                "Development"))
            await using (WebApplicationFactory<Program> first = CreateHost(
                factory,
                origin,
                directory.FullName))
            {
                using HttpClient client = CreateBrowser(first);
                client.DefaultRequestHeaders.Add(
                    "X-CSRF-TOKEN",
                    await GetCsrfTokenAsync(client));
                using HttpResponseMessage request = await client.PostAsJsonAsync(
                    path + "/request",
                    new { email = OwnerEmail },
                    TestToken);
                Assert.Equal(
                    HttpStatusCode.Accepted,
                    request.StatusCode);

                token = await ReadTokenAsync(
                    dbContext,
                    path,
                    1);
                Assert.NotEmpty(directory.GetFiles("key-*.xml"));
            }

            // Сервис, выпустивший ссылку, уже остановлен.
            await using var secondFactory = new WebApiTestFactory(
                ConnectionString,
                "Development");
            await using WebApplicationFactory<Program> second = CreateHost(
                secondFactory,
                origin,
                directory.FullName);
            using HttpClient restarted = CreateBrowser(second);
            restarted.DefaultRequestHeaders.Add(
                "X-CSRF-TOKEN",
                await GetCsrfTokenAsync(restarted));

            using HttpResponseMessage accepted = await restarted.PostAsJsonAsync(
                path,
                new { token },
                TestToken);
            Assert.Equal(
                HttpStatusCode.NoContent,
                accepted.StatusCode);
            using HttpResponseMessage replay = await restarted.PostAsJsonAsync(
                path,
                new { token },
                TestToken);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                replay.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Проверяет защиту почтовых команд и привязку токена запроса к личности.
    /// </summary>
    /// <returns>Задача проверки отказов и успешного запроса после входа.</returns>
    [Fact]
    public async Task Host_Csrf_RequiresMatchingCookieAndCurrentUser()
    {
        // Для проверки входа нужна реальная сессия владельца.
        await SetupAsync();
        LoginResult.Authenticated login = await LoginAsync();
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        NotificationsDbContext notificationsDbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await notificationsDbContext.Database.MigrateAsync(TestToken);

        const string confirm = "/account/confirm-email";
        const string reset = "/account/reset-password";
        const string request = confirm + "/request";
        const string header = "X-CSRF-TOKEN";

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> host = CreateHost(
            factory,
            "https://example.test");
        using HttpClient client = CreateBrowser(host);
        using HttpClient other = CreateBrowser(host);

        // Все четыре маршрута отклоняют запрос до вызова команды.
        await AssertCsrfRejectedAsync(
            client,
            request);
        await AssertCsrfRejectedAsync(
            client,
            confirm);
        await AssertCsrfRejectedAsync(
            client,
            reset + "/request");
        await AssertCsrfRejectedAsync(
            client,
            reset);

        // Одна cookie, повреждённый заголовок и токен чужого браузера не дают доступа.
        string anonymousToken = await GetCsrfTokenAsync(client);
        await AssertCsrfRejectedAsync(
            client,
            request);
        client.DefaultRequestHeaders.Add(
            header,
            "invalid");
        await AssertCsrfRejectedAsync(
            client,
            request);

        other.DefaultRequestHeaders.Add(
            header,
            anonymousToken);
        await AssertCsrfRejectedAsync(
            other,
            request);
        await GetCsrfTokenAsync(other);
        await AssertCsrfRejectedAsync(
            other,
            request);

        // После входа прежняя пара перестаёт действовать.
        client.DefaultRequestHeaders.Remove(header);
        client.DefaultRequestHeaders.Add(
            header,
            anonymousToken);
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"__Host-anonymizer.session={login.SessionToken}");
        await AssertCsrfRejectedAsync(
            client,
            request);

        // Проверяем источник события, чтобы не зависеть от скорости фоновой доставки.
        await using AsyncServiceScope inspection = host.Services.CreateAsyncScope();
        IdentityDbContext identityDbContext = inspection.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.False(await identityDbContext.OutboxMessages.AnyAsync(TestToken));
        Assert.False(await identityDbContext.UserTokens.AnyAsync(TestToken));
        Assert.False(await notificationsDbContext.EmailMessages.AnyAsync(TestToken));

        // Новая пара принадлежит вошедшему пользователю.
        client.DefaultRequestHeaders.Remove(header);
        client.DefaultRequestHeaders.Add(
            header,
            await GetCsrfTokenAsync(client));
        using HttpResponseMessage accepted = await client.PostAsJsonAsync(
            request,
            new { email = OwnerEmail },
            TestToken);
        Assert.Equal(
            HttpStatusCode.Accepted,
            accepted.StatusCode);

        // После отзыва сессии токен вошедшего пользователя больше не подходит.
        await ChangeOwnerPasswordAsync();
        await AssertCsrfRejectedAsync(
            client,
            request);
    }

    /// <summary>
    /// Сверяет безопасный отказ при некорректной паре токенов.
    /// </summary>
    /// <param name="client">Браузер с проверяемыми заголовками.</param>
    /// <param name="path">Путь почтовой команды.</param>
    /// <returns>Задача проверки ответа.</returns>
    private async Task AssertCsrfRejectedAsync(
        HttpClient client,
        string path)
    {
        // Даже при ошибке полей проверка подлинности запроса предшествует конвейеру команды.
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            path,
            new { email = OwnerEmail },
            TestToken);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestToken);
        Assert.Equal(
            "identity.csrf_rejected",
            problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
    }

    /// <summary>
    /// Создаёт отдельный клиент со своим набором защищённых cookie.
    /// </summary>
    /// <param name="host">Проверяемое приложение.</param>
    /// <returns>Клиент с адресом HTTPS для отправки форм.</returns>
    private static HttpClient CreateBrowser(WebApplicationFactory<Program> host)
    {
        // Защищённые cookie остаются внутри одного клиента.
        return host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });
    }

    /// <summary>
    /// Получает токен запроса для текущей сессии браузера.
    /// </summary>
    /// <param name="client">Клиент, сохраняющий cookie между запросами.</param>
    /// <returns>Значение заголовка для отправки формы.</returns>
    private async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        // Получаем токен через общедоступный маршрут приложения.
        JsonElement body = await client.GetFromJsonAsync<JsonElement>(
            "/api/auth/csrf",
            TestToken);

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }

    /// <summary>
    /// Проверяет обе ссылки от запроса до письма и изменения учётной записи.
    /// </summary>
    /// <returns>Задача сквозной проверки.</returns>
    [Fact]
    public async Task Host_EmailActions_DeliversLinksWithoutSavingSecrets()
    {
        // Начинаем с неподтверждённого адреса без прямой правки таблиц.
        await SetupAsync();

        // Миграции применяются отдельно от запуска приложения.
        var services = new ServiceCollection();
        services.AddNotificationsModule(ConnectionString);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope verification = provider.CreateAsyncScope();
        NotificationsDbContext dbContext = verification.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await dbContext.Database.MigrateAsync(TestToken);

        await using var factory = new WebApiTestFactory(
            ConnectionString,
            "Development");
        await using WebApplicationFactory<Program> host = CreateHost(
            factory,
            "https://example.test");
        Assert.NotNull(host.Services.GetService<IEmailSender>());

        using HttpClient client = CreateBrowser(host);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            await GetCsrfTokenAsync(client));

        const string confirm = "/account/confirm-email";
        const string reset = "/account/reset-password";
        const string newPassword = "another-owner-password";
        var address = new { email = OwnerEmail };

        // Переход на страницу не расходует ссылку.
        using HttpResponseMessage unknown = await client.PostAsJsonAsync(
            confirm + "/request",
            new { email = "unknown@example.test" },
            TestToken);
        Assert.Equal(
            HttpStatusCode.Accepted,
            unknown.StatusCode);
        Assert.Empty(await unknown.Content.ReadAsByteArrayAsync(TestToken));

        using HttpResponseMessage request = await client.PostAsJsonAsync(
            confirm + "/request",
            address,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Accepted,
            request.StatusCode);
        Assert.Empty(await request.Content.ReadAsByteArrayAsync(TestToken));
        string confirmation = await ReadTokenAsync(
            dbContext,
            confirm,
            1);
        using HttpResponseMessage page = await client.GetAsync(
            confirm,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            page.StatusCode);

        using HttpResponseMessage result = await client.PostAsJsonAsync(
            confirm,
            new { token = confirmation },
            TestToken);
        Assert.Equal(
            HttpStatusCode.NoContent,
            result.StatusCode);
        using HttpResponseMessage replay = await client.PostAsJsonAsync(
            confirm,
            new { token = confirmation },
            TestToken);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            replay.StatusCode);
        Assert.Empty(await replay.Content.ReadAsByteArrayAsync(TestToken));

        // Ошибка политики пароля не должна расходовать вторую ссылку.
        using HttpResponseMessage forgot = await client.PostAsJsonAsync(
            reset + "/request",
            address,
            TestToken);
        Assert.Equal(
            HttpStatusCode.Accepted,
            forgot.StatusCode);
        string token = await ReadTokenAsync(
            dbContext,
            reset,
            2);
        using HttpResponseMessage weak = await client.PostAsJsonAsync(
            reset,
            new { token, newPassword = "short" },
            TestToken);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            weak.StatusCode);
        Assert.Empty(await weak.Content.ReadAsByteArrayAsync(TestToken));

        using HttpResponseMessage changed = await client.PostAsJsonAsync(
            reset,
            new { token, newPassword },
            TestToken);
        Assert.Equal(
            HttpStatusCode.NoContent,
            changed.StatusCode);
        await LoginAsync(password: newPassword);

        // Из пятнадцати запросов за минуту семь уже выполнены.
        for (int attempt = 8; attempt <= 15; attempt++)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                reset + "/request",
                new { email = "absent@example.test" },
                TestToken);
            Assert.Equal(
                HttpStatusCode.Accepted,
                response.StatusCode);
        }

        using HttpResponseMessage limited = await client.PostAsJsonAsync(
            reset + "/request",
            address,
            TestToken);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            limited.StatusCode);

        // Исчерпанный лимит команд не мешает открыть страницу и проверить состояние хоста.
        using HttpResponseMessage resetPage = await client.GetAsync(
            reset,
            TestToken);
        using HttpResponseMessage live = await client.GetAsync(
            "/health/live",
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            resetPage.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            live.StatusCode);

        // Попытки отправки писем не расходуют отдельный лимит входа.
        var credentials = new { email = OwnerEmail, password = newPassword };
        using HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/auth/login",
            credentials,
            TestToken);
        Assert.Equal(
            HttpStatusCode.OK,
            login.StatusCode);
        Assert.Single(login.Headers.GetValues("Set-Cookie"));
    }

    /// <summary>
    /// Подключает тестовый транспорт и при необходимости публичные страницы.
    /// </summary>
    /// <param name="factory">Фабрика хоста с изолированной базой.</param>
    /// <param name="origin">Доверенный адрес для одноразовых ссылок.</param>
    /// <param name="keysPath">Общий каталог для проверки перезапуска.</param>
    /// <returns>Хост с обеими фоновыми службами.</returns>
    private WebApplicationFactory<Program> CreateHost(
        WebApiTestFactory factory,
        string? origin = null,
        string? keysPath = null)
    {
        // Отправку выполняет только обработчик очереди.
        SmtpOptions smtp = SmtpEmailSenderTests.CreateOptions(_mail.Container);

        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "Notifications:Enabled",
                "true");
            builder.UseSetting(
                "Notifications:Smtp:Host",
                smtp.Host);
            builder.UseSetting(
                "Notifications:Smtp:Port",
                smtp.Port.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting(
                "Notifications:Smtp:FromAddress",
                smtp.FromAddress);
            builder.UseSetting(
                "Notifications:Smtp:Security",
                smtp.Security);

            if (origin is not null)
            {
                builder.UseSetting(
                    "Notifications:PublicOrigin",
                    origin);
            }

            if (keysPath is not null)
            {
                builder.UseSetting(
                    "DataProtection:KeysPath",
                    keysPath);
            }
        });
    }

    /// <summary>
    /// Извлекает ссылку из принятого письма после сохранения результата доставки.
    /// </summary>
    /// <param name="dbContext">Контекст очереди.</param>
    /// <param name="path">Путь страницы действия.</param>
    /// <param name="count">Ожидаемое число принятых писем.</param>
    /// <param name="recipient">Ожидаемый адрес получателя.</param>
    /// <returns>Одноразовое значение из фрагмента адреса.</returns>
    private async Task<string> ReadTokenAsync(
        NotificationsDbContext dbContext,
        string path,
        int count,
        string recipient = OwnerEmail)
    {
        // Ждём окончания доставки и сверяем обе версии письма.
        while (await dbContext.EmailMessages.CountAsync(
            item => item.Status == EmailMessageStatus.Sent,
            TestToken) < count)
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(100),
                TestToken);
        }

        using JsonDocument document = await SmtpEmailSenderTests.ReadLatestAsync(
            _mail.Container,
            TestToken);
        JsonElement message = document.RootElement;
        Assert.Equal(
            recipient,
            message.GetProperty("To")[0].GetProperty("Address").GetString());
        string prefix = $"https://example.test{path}#token=";
        string line = message.GetProperty("Text").GetString()!.Split('\n')
            .Single(item => item.StartsWith(
                prefix,
                StringComparison.Ordinal)).Trim();
        Assert.Contains(
            line,
            message.GetProperty("HTML").GetString(),
            StringComparison.Ordinal);

        string token = line[prefix.Length..];

        Assert.NotEmpty(token);
        Assert.False(await dbContext.EmailMessages.AnyAsync(
            item =>
            item.TextBody.Contains(token) || (item.HtmlBody != null && item.HtmlBody.Contains(token)),
            TestToken));

        return token;
    }

    /// <summary>
    /// Поднимает почтовый сервер до начала отсчёта времени сценария.
    /// </summary>
    public sealed class MailServer : IAsyncLifetime
    {
        /// <summary>
        /// Контейнер, принадлежащий тестам хоста.
        /// </summary>
        internal IContainer Container { get; } = SmtpEmailSenderTests.CreateMailpit();

        /// <summary>
        /// Дожидается готовности транспорта и интерфейса чтения.
        /// </summary>
        /// <returns>Задача запуска.</returns>
        public async Task InitializeAsync()
        {
            // Отдельный срок учитывает одновременный запуск контейнеров полного прогона.
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Container.StartAsync(limit.Token);
        }

        /// <summary>
        /// Освобождает контейнер после проверки.
        /// </summary>
        /// <returns>Задача остановки.</returns>
        public Task DisposeAsync()
        {
            // Все сообщения удаляются вместе с тестовым сервером.
            return Container.DisposeAsync().AsTask();
        }
    }
}

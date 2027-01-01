using System.Net;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет схему аутентификации хоста без обращения к хранилищу сессий.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SessionAuthenticationHandlerTests
{
    private const string ConnectionString = "Host=localhost;Database=unused;Port=1";
    private const string CookieName = "__Host-anonymizer.session";

    /// <summary>
    /// Проверяет, что без файла cookie запрос остаётся анонимным и проверка сессии не запускается.
    /// </summary>
    /// <returns>Задача проверки результата аутентификации.</returns>
    [Fact]
    public async Task HandleAuthenticateAsync_WithoutCookie_ReturnsNoResult()
    {
        // Любой вызов валидатора без токена должен прервать проверку.
        await using var factory = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> host = WithUnavailableStore(factory);
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";

        // Запрашиваем именно схему по умолчанию, которую использует хост.
        AuthenticateResult result = await context.AuthenticateAsync();

        Assert.True(result.None);
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    /// <summary>
    /// Игнорирует cookie по HTTP до проверки хранилища и не изменяет её.
    /// </summary>
    /// <returns>Задача проверки отказа от аутентификации без обращения к валидатору.</returns>
    [Fact]
    public async Task HandleAuthenticateAsync_InsecureCookie_SkipsSessionValidation()
    {
        await using var factory = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> host = WithUnavailableStore(factory);
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "http";
        context.Request.Headers.Cookie = $"{CookieName}=test-session";

        AuthenticateResult result = await context.AuthenticateAsync();

        Assert.True(result.None);
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    /// <summary>
    /// Проверяет удаление недействительной сессии без раскрытия токена и причины отказа.
    /// </summary>
    /// <param name="token">Некорректное или неоднозначное значение в запросе.</param>
    /// <returns>Задача проверки отказа и заголовка ответа.</returns>
    [Theory]
    [InlineData("")]
    [InlineData("invalid-session-token")]
    [InlineData("first; __Host-anonymizer.session=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task HandleAuthenticateAsync_InvalidCookie_DeletesCookie(string token)
    {
        // Некорректный формат распознаёт настоящий валидатор до обращения к базе.
        await using var host = new WebApiTestFactory(ConnectionString);
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";
        context.Request.Headers.Cookie = $"{CookieName}={token}";

        AuthenticateResult result = await context.AuthenticateAsync();

        // Отказ не содержит исходного токена и не создаёт доверенную личность.
        Assert.Null(result.Principal);
        Assert.Equal(
            "Сессия недействительна.",
            result.Failure?.Message);

        SetCookieHeaderValue cookie = Assert.Single(context.Response.GetTypedHeaders().SetCookie);
        Assert.Equal(
            CookieName,
            cookie.Name.Value);
        Assert.Equal(
            0,
            cookie.Value.Length);
        Assert.Equal(
            DateTimeOffset.UnixEpoch,
            cookie.Expires);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(
            Microsoft.Net.Http.Headers.SameSiteMode.Strict,
            cookie.SameSite);
        Assert.Equal(
            "/",
            cookie.Path.Value);
        Assert.False(cookie.Domain.HasValue);
    }

    /// <summary>
    /// Проверяет, что ошибка чтения или отмена не превращается в отказ с удалением сессии.
    /// </summary>
    /// <param name="cancelled">Запрос отменён до вызова валидатора.</param>
    /// <returns>Задача проверки исходного исключения.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAuthenticateAsync_ValidationInterrupted_PreservesCookie(bool cancelled)
    {
        // Оба исхода отличаются от решения о недействительности токена.
        await using var factory = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> host = WithUnavailableStore(factory);
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";
        context.Request.Headers.Cookie = $"{CookieName}=test-session";
        context.RequestAborted = new CancellationToken(cancelled);

        if (cancelled)
        {
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => context.AuthenticateAsync());
            Assert.Equal(
                context.RequestAborted,
                error.CancellationToken);
        }
        else
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => context.AuthenticateAsync());
            Assert.Equal(
                "Хранилище недоступно.",
                error.Message);
        }

        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    /// <summary>
    /// Проверяет независимость диагностики хоста от хранилища сессий.
    /// </summary>
    /// <param name="scheme">Схема запроса.</param>
    /// <param name="path">Путь проверки состояния приложения.</param>
    /// <param name="expected">Ожидаемый ответ при недоступном PostgreSQL.</param>
    /// <returns>Задача проверки ответа хоста.</returns>
    [Theory]
    [InlineData("http", "/health/live", HttpStatusCode.OK)]
    [InlineData("http", "/health/ready", HttpStatusCode.ServiceUnavailable)]
    [InlineData("https", "/health/live", HttpStatusCode.OK)]
    [InlineData("https", "/health/ready", HttpStatusCode.ServiceUnavailable)]
    public async Task Health_WithSessionCookie_SkipsSessionValidation(
        string scheme,
        string path,
        HttpStatusCode expected)
    {
        // Даже при наличии токена состояние приложения проверяется без аутентификации.
        await using var factory = new WebApiTestFactory(ConnectionString);
        await using WebApplicationFactory<Program> host = WithUnavailableStore(factory);
        using HttpClient client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"{scheme}://example.test")
        });
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{CookieName}=test-session");

        using HttpResponseMessage response = await client.GetAsync(path);

        Assert.Equal(
            expected,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// Подменяет только проверку сессии, сохраняя регистрацию схемы в приложении.
    /// </summary>
    /// <param name="factory">Фабрика тестового приложения.</param>
    /// <returns>Хост с недоступным хранилищем сессий.</returns>
    private static WebApplicationFactory<Program> WithUnavailableStore(WebApiTestFactory factory)
    {
        // Любое обращение к валидатору становится наблюдаемой ошибкой.
        return factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ISessionValidator, ThrowingSessionValidator>()));
    }

    /// <summary>
    /// Имитирует недоступное хранилище сессий.
    /// </summary>
    private sealed class ThrowingSessionValidator : ISessionValidator
    {
        /// <summary>
        /// Прерывает проверку при первом обращении к хранилищу.
        /// </summary>
        /// <param name="token">Токен сессии.</param>
        /// <param name="cancellationToken">Отмена запроса.</param>
        /// <returns>Результат не возвращается.</returns>
        /// <exception cref="InvalidOperationException">Хранилище недоступно.</exception>
        public Task<Result<ValidatedSession, OperationError>> ValidateAsync(
            string? token,
            CancellationToken cancellationToken)
        {
            // Отменённый запрос не должен дойти до чтения данных.
            cancellationToken.ThrowIfCancellationRequested();

            throw new InvalidOperationException("Хранилище недоступно.");
        }
    }
}

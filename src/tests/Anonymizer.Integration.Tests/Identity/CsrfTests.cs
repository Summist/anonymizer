using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет выдачу токена защиты от подделки запросов без подключения почтовых служб.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CsrfTests
{
    private const string ConnectionString = "Host=localhost;Database=unused;Port=1";

    /// <summary>
    /// Проверяет выдачу отдельного токена запроса и защищённой cookie анонимному клиенту.
    /// </summary>
    /// <returns>Задача проверки ответа и параметров cookie.</returns>
    [Fact]
    public async Task GetCsrf_AnonymousRequest_ReturnsTokenAndSecureCookie()
    {
        // Для выдачи токена не нужны сессия, почтовый сервер и доступ к базе.
        using var logs = new RecordingLoggerProvider();
        await using var host = new WebApiTestFactory(
            ConnectionString,
            loggerProvider: logs);
        using HttpClient client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test")
        });

        using HttpResponseMessage response = await client.GetAsync("/api/auth/csrf");

        // Ответ содержит только токен запроса и не допускает кеширования.
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonProperty field = Assert.Single(body.EnumerateObject());
        Assert.Equal(
            "token",
            field.Name);
        string token = Assert.IsType<string>(field.Value.GetString());
        Assert.False(string.IsNullOrWhiteSpace(token));

        // Значение для браузера остаётся недоступным для чтения из сценариев страницы.
        string header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var cookie = SetCookieHeaderValue.Parse(header);

        Assert.Equal(
            "__Host-anonymizer.csrf",
            cookie.Name.Value);
        Assert.True(cookie.Value.Length > 0);
        Assert.NotEqual(
            cookie.Value.Value,
            token);
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal(
            SameSiteMode.Strict,
            cookie.SameSite);
        Assert.Equal(
            "/",
            cookie.Path.Value);
        Assert.False(cookie.Domain.HasValue);

        // Даже при нарушении не печатаем содержимое пары в отчёте проверки.
        bool leaked = logs.Entries.Any(entry =>
            entry.Message.Contains(
                token,
                StringComparison.Ordinal)
            || entry.Message.Contains(
                cookie.Value.Value!,
                StringComparison.Ordinal));
        Assert.False(leaked);
    }

    /// <summary>
    /// Проверяет отказ без выдачи токена и cookie при обращении по HTTP.
    /// </summary>
    /// <returns>Задача проверки отказа на незащищённом соединении.</returns>
    [Fact]
    public async Task GetCsrf_PlainHttp_RejectsRequestWithoutCookie()
    {
        // Ошибка конфигурации HTTPS не должна приводить к выдаче токена без защиты.
        await using var host = new WebApiTestFactory(ConnectionString);
        using HttpClient client = host.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/auth/csrf");

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            "identity.csrf_rejected",
            body.GetProperty("code").GetString());
        Assert.False(body.TryGetProperty(
            "token",
            out _));
    }
}

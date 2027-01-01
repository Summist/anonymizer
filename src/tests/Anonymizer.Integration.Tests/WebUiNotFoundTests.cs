using System.Net;
using System.Net.Http.Headers;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.FileProviders;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет страницу ненайденного маршрута WebUI без обращения к PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WebUiNotFoundTests
{
    private const string ConnectionString = "Host=localhost;Database=unused;Port=1";
    private const string Index = "<!doctype html><html><body><div id=\"root\"></div></body></html>";

    /// <summary>
    /// Проверяет выдачу оболочки WebUI только для навигации браузера.
    /// </summary>
    [Theory]
    [InlineData("GET", "/unknown-page", "text/html", true)]
    [InlineData("GET", "/unknown/nested", "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8", true)]
    [InlineData("GET", "/api/unknown", "text/html", false)]
    [InlineData("GET", "/account/unknown", "text/html", false)]
    [InlineData("GET", "/health/unknown", "text/html", false)]
    [InlineData("GET", "/openapi/unknown", "text/html", false)]
    [InlineData("GET", "/assets/unknown", "text/html", false)]
    [InlineData("GET", "/fonts/unknown", "text/html", false)]
    [InlineData("GET", "/emails/unknown", "text/html", false)]
    [InlineData("GET", "/API/unknown", "text/html", false)]
    [InlineData("GET", "/missing.js", "text/html", false)]
    [InlineData("GET", "/missing.js/", "text/html", false)]
    [InlineData("GET", "/unknown-page", "application/json", false)]
    [InlineData("GET", "/unknown-page", "*/*", false)]
    [InlineData("GET", "/unknown-page", null, false)]
    [InlineData("GET", "/unknown-page", "text/html;q=0", false)]
    [InlineData("POST", "/unknown-page", "text/html", false)]
    [InlineData("HEAD", "/unknown-page", "text/html", true)]
    public async Task UnknownRoute_ReturnsNotFound_WithShellOnlyForBrowserNavigation(
        string method,
        string path,
        string? accept,
        bool expectedShell)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("anonymizer-webui-");

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(root.FullName, "index.html"),
                Index,
                CancellationToken.None);

            using var provider = new PhysicalFileProvider(root.FullName);
            await using var factory = new WebApiTestFactory(ConnectionString);
            await using WebApplicationFactory<Program> host = WithWebRoot(
                factory,
                root.FullName,
                provider);
            using HttpClient client = host.CreateClient();
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (accept is not null)
            {
                request.Headers.Accept.ParseAdd(accept);
            }

            using HttpResponseMessage response = await client.SendAsync(
                request,
                CancellationToken.None);
            string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            if (expectedShell)
            {
                Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Equal(Index.Length, response.Content.Headers.ContentLength);

                if (method == "HEAD")
                {
                    Assert.Empty(body);
                }
                else
                {
                    Assert.Equal(Index, body);
                }
            }
            else
            {
                Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
                Assert.DoesNotContain("id=\"root\"", body, StringComparison.Ordinal);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Проверяет, что отсутствие сборки интерфейса не меняет обычный ответ 404.
    /// </summary>
    [Fact]
    public async Task UnknownRoute_WithoutIndex_ReturnsNotFoundWithoutShell()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("anonymizer-webui-");

        try
        {
            using var provider = new PhysicalFileProvider(root.FullName);
            await using var factory = new WebApiTestFactory(ConnectionString);
            await using WebApplicationFactory<Program> host = WithWebRoot(
                factory,
                root.FullName,
                provider);
            using HttpClient client = host.CreateClient();
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "/unknown-page");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

            using HttpResponseMessage response = await client.SendAsync(
                request,
                CancellationToken.None);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Null(response.Content.Headers.ContentType);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Проверяет, что резервный WebUI не подменяет правильные ответы существующих маршрутов.
    /// </summary>
    [Theory]
    [InlineData("GET", "/", HttpStatusCode.OK, "text/html")]
    [InlineData("GET", "/health/live", HttpStatusCode.OK, "application/json")]
    [InlineData("GET", "/api/auth/login", HttpStatusCode.MethodNotAllowed, null)]
    public async Task KnownRoute_PreservesExistingResponse(
        string method,
        string path,
        HttpStatusCode expectedStatus,
        string? expectedMediaType)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("anonymizer-webui-");

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(root.FullName, "index.html"),
                Index,
                CancellationToken.None);

            using var provider = new PhysicalFileProvider(root.FullName);
            await using var factory = new WebApiTestFactory(ConnectionString);
            await using WebApplicationFactory<Program> host = WithWebRoot(
                factory,
                root.FullName,
                provider);
            using HttpClient client = host.CreateClient();
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

            using HttpResponseMessage response = await client.SendAsync(
                request,
                CancellationToken.None);

            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.Equal(expectedMediaType, response.Content.Headers.ContentType?.MediaType);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Проверяет, что неизвестный пользовательский маршрут не обращается к хранилищу сессий.
    /// </summary>
    [Fact]
    public async Task UnknownRoute_WithCookieAndUnavailableDatabase_ReturnsNotFoundWithoutChangingCookie()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("anonymizer-webui-");

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(root.FullName, "index.html"),
                Index,
                CancellationToken.None);

            using var provider = new PhysicalFileProvider(root.FullName);
            await using var factory = new WebApiTestFactory(ConnectionString);
            await using WebApplicationFactory<Program> host = WithWebRoot(
                factory,
                root.FullName,
                provider);
            using HttpClient client = host.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            using var request = new HttpRequestMessage(HttpMethod.Get, "/unknown-page");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
            request.Headers.Add("Cookie", "__Host-anonymizer.session=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");

            using HttpResponseMessage response = await client.SendAsync(
                request,
                CancellationToken.None);
            string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(Index, body);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static WebApplicationFactory<Program> WithWebRoot(
        WebApiTestFactory factory,
        string webRootPath,
        IFileProvider provider)
    {
        return factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices((context, _) =>
            {
                context.HostingEnvironment.WebRootPath = webRootPath;
                context.HostingEnvironment.WebRootFileProvider = provider;
            });
        });
    }
}

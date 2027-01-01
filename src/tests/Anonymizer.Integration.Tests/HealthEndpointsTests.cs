using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет health-эндпоинты и OpenAPI-документ минимального хоста Web.Api на реальном PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresWebApiCollectionDefinition.Name)]
public sealed class HealthEndpointsTests
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт набор тестов на общей фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура коллекции, поднятая xUnit перед созданием класса.</param>
    public HealthEndpointsTests(PostgresDatabaseFixture fixture)
    {
        // Проверяем зависимость и сохраняем ссылку для построения строк подключения.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что liveness отвечает 200 с фиксированным JSON, даже когда PostgreSQL недоступен.
    /// </summary>
    [Fact]
    public async Task GetHealthLive_WhenDatabaseIsUnavailable_ReturnsOkWithStatusOk()
    {
        // Направляем подключение на закрытый loopback-порт: хост стартует, но БД заведомо недоступна.
        using var factory = new WebApiTestFactory(CreateUnavailableConnectionString());
        using HttpClient client = factory.CreateClient();

        // Liveness не должен обращаться к БД и обязан ответить фиксированным JSON.
        using HttpResponseMessage response = await client.GetAsync(
            "/health/live",
            CancellationToken.None);
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // Проверяем статус, тип содержимого и точное тело без лишних полей.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("{\"status\":\"ok\"}", body);
    }

    /// <summary>
    /// Проверяет, что readiness возвращает 200, когда PostgreSQL принимает соединения и выполняет SELECT 1.
    /// </summary>
    [Fact]
    public async Task GetHealthReady_WhenDatabaseIsAvailable_ReturnsOkWithStatusOk()
    {
        // Подключаем хост к настоящему контейнеру PostgreSQL из фикстуры.
        using var factory = new WebApiTestFactory(_fixture.ConnectionString);
        using HttpClient client = factory.CreateClient();

        // Проверка готовности должна открыть соединение, выполнить SELECT 1 и вернуть успешный статус.
        using HttpResponseMessage response = await client.GetAsync(
            "/health/ready",
            CancellationToken.None);
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // Тело успешного ответа совпадает с liveness и не содержит дополнительных подробностей.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"status\":\"ok\"}", body);
    }

    /// <summary>
    /// Проверяет, что при недоступном PostgreSQL readiness возвращает безопасный 503 без секретов и стектрейса в теле и логах.
    /// </summary>
    [Fact]
    public async Task GetHealthReady_WhenDatabaseIsUnavailable_ReturnsServiceUnavailableWithoutSecretsOrExceptionDetails()
    {
        // Сохраняем пароль контейнера в строке подключения, чтобы проверить его отсутствие в ответе и логах.
        var fixtureBuilder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString);
        string password = fixtureBuilder.Password ?? throw new InvalidOperationException("Строка подключения фикстуры не содержит пароль.");
        string unavailableConnectionString = CreateUnavailableConnectionString();
        var logs = new RecordingLoggerProvider();

        // Поднимаем хост с недоступной БД и перехватываем все записи логгера.
        using var factory = new WebApiTestFactory(
            unavailableConnectionString,
            loggerProvider: logs);
        using HttpClient client = factory.CreateClient();

        // Readiness обязан вернуть 503 с обобщённым статусом, не раскрывая детали подключения.
        using HttpResponseMessage response = await client.GetAsync(
            "/health/ready",
            CancellationToken.None);
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // В теле только статус: ни пароля, ни строки подключения, ни имени исключения и стектрейса.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"status\":\"unavailable\"}", body);
        Assert.DoesNotContain(
            password,
            body,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Host=",
            body,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Npgsql",
            body,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Exception",
            body,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            " at ",
            body,
            StringComparison.Ordinal);

        // В логах готовности должно быть только безопасное предупреждение без секрета и текста исключения.
        Assert.Contains(
            logs.Entries,
            entry => entry.Category.Contains(
                "HealthEndpoints",
                StringComparison.Ordinal)
                && entry.Message.Contains(
                    "готовности",
                    StringComparison.Ordinal));
        Assert.All(
            logs.Entries.Where(entry => entry.Category.Contains(
                "HealthEndpoints",
                StringComparison.Ordinal)),
            entry =>
            {
                // Сообщение не содержит пароля и полной строки подключения.
                Assert.DoesNotContain(
                    password,
                    entry.Message,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    unavailableConnectionString,
                    entry.Message,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "Host=",
                    entry.Message,
                    StringComparison.OrdinalIgnoreCase);

                // В лог не передавался объект исключения, поэтому стектрейс отсутствует.
                Assert.Null(entry.ExceptionText);
                Assert.DoesNotContain(
                    " at ",
                    entry.Message,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "StackTrace",
                    entry.Message,
                    StringComparison.Ordinal);
            });
    }

    /// <summary>
    /// Проверяет, что readiness укладывается в собственный таймаут около двух секунд, когда PostgreSQL не отвечает.
    /// </summary>
    [Fact]
    public async Task GetHealthReady_WhenDatabaseDoesNotRespond_ReturnsServiceUnavailableWithinTimeout()
    {
        // Поднимаем TCP-приёмник, который принимает соединение и молчит: Npgsql будет ждать ответа до отмены.
        await using var server = new NonRespondingTcpServer();
        int port = server.Start();
        string connectionString = CreateConnectionStringForPort(port);
        using var factory = new WebApiTestFactory(connectionString);
        using HttpClient client = factory.CreateClient();

        // Замеряем время запроса: собственный лимит readiness должен сработать примерно через две секунды.
        var stopwatch = Stopwatch.StartNew();
        using HttpResponseMessage response = await client.GetAsync(
            "/health/ready",
            CancellationToken.None);
        stopwatch.Stop();
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // Ответ безопасный и быстрый: без ожидания стандартного таймаута Npgsql в 15 секунд.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"status\":\"unavailable\"}", body);
        Assert.InRange(
            stopwatch.Elapsed,
            TimeSpan.FromSeconds(1.5),
            TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Проверяет, что в Development доступен OpenAPI-документ с health-маршрутами.
    /// </summary>
    [Fact]
    public async Task GetOpenApiDocument_InDevelopment_ReturnsDocumentWithHealthRoutes()
    {
        // В Development хост включает генерацию OpenAPI и отдаёт документ v1.
        using var factory = new WebApiTestFactory(
            _fixture.ConnectionString,
            "Development");
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(
            "/openapi/v1.json",
            CancellationToken.None);
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // Документ должен быть JSON и описывать оба health-маршрута методом GET.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(body);
        JsonElement paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/health/live",
            out JsonElement livePath));
        Assert.True(paths.TryGetProperty(
            "/health/ready",
            out JsonElement readyPath));
        Assert.True(livePath.TryGetProperty(
            "get",
            out _));
        Assert.True(readyPath.TryGetProperty(
            "get",
            out _));
    }

    /// <summary>
    /// Проверяет, что вне Development OpenAPI-документ не публикуется.
    /// </summary>
    [Fact]
    public async Task GetOpenApiDocument_OutsideDevelopment_ReturnsNotFound()
    {
        // В Production маршрут OpenAPI не должен регистрироваться.
        using var factory = new WebApiTestFactory(
            _fixture.ConnectionString,
            "Production");
        using HttpClient client = factory.CreateClient();

        // Запрос к незарегистрированному маршруту возвращает 404.
        using HttpResponseMessage response = await client.GetAsync(
            "/openapi/v1.json",
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Создаёт строку подключения к закрытому loopback-порту с учётными данными тестового контейнера.
    /// </summary>
    /// <returns>Строка подключения, при которой PostgreSQL заведомо недоступен.</returns>
    private string CreateUnavailableConnectionString()
    {
        // Занимаем эфемерный порт и сразу освобождаем его: после этого подключение получит отказ.
        return CreateConnectionStringForPort(GetClosedLoopbackPort());
    }

    /// <summary>
    /// Создаёт строку подключения к loopback-порту с учётными данными тестового контейнера.
    /// </summary>
    /// <param name="port">Порт, на который будет направлено подключение.</param>
    /// <returns>Строка подключения с отключённым пулом и сохранёнными учётными данными.</returns>
    private string CreateConnectionStringForPort(int port)
    {
        // Берём логин и пароль контейнера, но меняем адрес на loopback и подставляем нужный порт.
        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString)
        {
            Host = IPAddress.Loopback.ToString(),
            Port = port,
            Pooling = false
        };

        // Отключаем пул, чтобы каждый тест начинал с нового TCP-подключения без повторного использования.
        return builder.ConnectionString;
    }

    /// <summary>
    /// Находит свободный loopback-порт и освобождает его для проверки отказа в соединении.
    /// </summary>
    /// <returns>Номер порта, который больше никто не слушает.</returns>
    private static int GetClosedLoopbackPort()
    {
        // Слушатель с портом 0 получает свободный эфемерный порт от операционной системы.
        var listener = new TcpListener(
            IPAddress.Loopback,
            0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        // После остановки слушателя подключение к порту должно получить отказ.
        listener.Stop();

        return port;
    }
}

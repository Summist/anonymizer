using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Создаёт тестовый хост <c>Anonymizer.Web.Api</c> в памяти с заданной строкой подключения PostgreSQL.
/// </summary>
internal sealed class WebApiTestFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly string _environment;
    private readonly ILoggerProvider? _loggerProvider;

    /// <summary>
    /// Создаёт фабрику с заданной строкой подключения, окружением и необязательным перехватчиком логов.
    /// </summary>
    /// <param name="connectionString">Строка подключения, которая подставляется в <c>ConnectionStrings:Postgres</c>.</param>
    /// <param name="environment">Имя окружения ASP.NET Core; по умолчанию <c>Testing</c>.</param>
    /// <param name="loggerProvider">Необязательный провайдер логов для проверки записей приложения.</param>
    public WebApiTestFactory(
        string connectionString,
        string environment = "Testing",
        ILoggerProvider? loggerProvider = null)
    {
        // Сохраняем параметры до создания хоста: WAF вызывает ConfigureWebHost лениво.
        _connectionString = connectionString;
        _environment = environment;
        _loggerProvider = loggerProvider;
    }

    /// <summary>
    /// Настраивает окружение, строку подключения и перехват логов для тестового хоста.
    /// </summary>
    /// <param name="builder">Построитель веб-хоста, который создаёт <see cref="WebApplicationFactory{TEntryPoint}"/>.</param>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Проверяем аргумент до настройки, чтобы ошибка теста была явной.
        ArgumentNullException.ThrowIfNull(builder);

        // Окружение выбирает набор middleware и доступность OpenAPI.
        builder.UseEnvironment(_environment);

        // Передаём строку через настройки хоста: они доступны Program ещё при чтении конфигурации.
        builder.UseSetting(
            "ConnectionStrings:Postgres",
            _connectionString);

        // Дублируем значение последним источником конфигурации, чтобы локальные user-secrets не переопределили тест.
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = _connectionString
            });
        });

        // При необходимости подключаем перехватчик логов, не отключая остальные провайдеры.
        if (_loggerProvider is not null)
        {
            builder.ConfigureLogging(logging => logging.AddProvider(_loggerProvider));
        }
    }
}

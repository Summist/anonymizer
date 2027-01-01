using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет отказ хоста при отсутствии обязательной строки подключения PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WebApiStartupTests
{
    /// <summary>
    /// Проверяет, что хост не стартует без строки подключения и сообщает ключ настройки без раскрытия значения.
    /// </summary>
    [Fact]
    public void CreateClient_WhenPostgresConnectionStringIsMissing_ThrowsClearStartupErrorWithoutSecret()
    {
        // Передаём пробельную строку через тестовую конфигурацию, чтобы не зависеть от окружения машины.
        using var factory = new WebApiTestFactory("   ");

        // Первое создание клиента запускает хост и должно упасть на проверке конфигурации.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
        {
            // Создание клиента инициирует сборку и запуск приложения.
            _ = factory.CreateClient();
        });

        // Текст ошибки называет ключ настройки и не содержит значения строки подключения.
        Assert.Contains(
            "ConnectionStrings:Postgres",
            exception.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Host=",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "Password=",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }
}

using Anonymizer.Infrastructure.Postgres.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет регистрацию инфраструктуры PostgreSQL в DI.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresWebApiCollectionDefinition.Name)]
public sealed class WebApiDependencyInjectionTests
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт тесты на общей фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура коллекции, поднятая xUnit перед созданием класса.</param>
    public WebApiDependencyInjectionTests(PostgresDatabaseFixture fixture)
    {
        // Проверяем зависимость и сохраняем ссылку для строки подключения.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что расширение DI отклоняет отсутствующую, пустую или пробельную строку подключения.
    /// </summary>
    /// <param name="connectionString">Некорректная строка подключения из набора данных теста.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddPostgresInfrastructure_WithBlankConnectionString_ThrowsArgumentException(string? connectionString)
    {
        // Коллекция сервисов без строки подключения не должна получать регистрации.
        IServiceCollection services = new ServiceCollection();

        // Пустая или отсутствующая строка отклоняется до создания источника данных.
        Assert.ThrowsAny<ArgumentException>(() => services.AddPostgresInfrastructure(connectionString!));
        Assert.Empty(services);
    }

    /// <summary>
    /// Проверяет, что источник данных регистрируется как singleton и доступен во всех scope.
    /// </summary>
    [Fact]
    public void Scope_ResolvesNpgsqlDataSourceAsSingleton()
    {
        // Поднимаем хост с рабочей строкой подключения; соединение с БД при разрешении сервисов не открывается.
        using var factory = new WebApiTestFactory(_fixture.ConnectionString);
        IServiceProvider root = factory.Services;
        NpgsqlDataSource rootDataSource = root.GetRequiredService<NpgsqlDataSource>();

        // Создаём две независимые области DI и сравниваем экземпляры источника данных.
        using IServiceScope firstScope = root.CreateScope();
        using IServiceScope secondScope = root.CreateScope();
        NpgsqlDataSource firstScopeDataSource = firstScope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        NpgsqlDataSource secondScopeDataSource = secondScope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();

        // Источник данных один на контейнер, поэтому оба scope получают тот же экземпляр.
        Assert.Same(rootDataSource, firstScopeDataSource);
        Assert.Same(rootDataSource, secondScopeDataSource);
    }

    /// <summary>
    /// Проверяет, что разрешённый из DI источник данных открывает соединение и выполняет запрос.
    /// </summary>
    /// <returns>Задача асинхронной проверки подключения.</returns>
    [Fact]
    public async Task Scope_ResolvedNpgsqlDataSource_ExecutesSelectOne()
    {
        // Поднимаем хост и берём источник данных из scope.
        using var factory = new WebApiTestFactory(_fixture.ConnectionString);
        using IServiceScope scope = factory.Services.CreateScope();
        NpgsqlDataSource dataSource = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();

        // Открываем соединение и выполняем простой запрос, как health-check готовности.
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT 1",
            connection);
        object? result = await command.ExecuteScalarAsync();

        // Сервер должен вернуть единицу, подтверждая работоспособность зарегистрированного источника данных.
        Assert.Equal(1, Assert.IsType<int>(result));
    }
}

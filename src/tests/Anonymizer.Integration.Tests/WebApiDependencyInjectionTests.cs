using System.Data;
using System.Data.Common;

using Anonymizer.BuildingBlocks.Persistence;
using Anonymizer.Infrastructure.Postgres;
using Anonymizer.Infrastructure.Postgres.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет регистрацию инфраструктуры PostgreSQL в DI и работу транзакции через разрешённые из контейнера сервисы.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresWebApiCollectionDefinition.Name)]
public sealed class WebApiDependencyInjectionTests
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт набор тестов на общей фикстуре с контейнером PostgreSQL.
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
    /// Проверяет, что источник данных является singleton, а контекст, его интерфейс и UnitOfWork — scoped с общим экземпляром контекста.
    /// </summary>
    [Fact]
    public void Scope_ResolvesPostgresServicesWithExpectedLifetimes()
    {
        // Поднимаем хост с рабочей строкой подключения; соединение с БД при разрешении сервисов не открывается.
        using var factory = new WebApiTestFactory(_fixture.ConnectionString);
        IServiceProvider root = factory.Services;
        NpgsqlDataSource rootDataSource = root.GetRequiredService<NpgsqlDataSource>();

        // Создаём две независимые области DI для проверки scoped-времени жизни.
        using IServiceScope firstScope = root.CreateScope();
        using IServiceScope secondScope = root.CreateScope();

        // В одном scope интерфейс контекста и конкретный тип должны указывать на один экземпляр.
        PostgresTransactionContext firstContext = firstScope.ServiceProvider.GetRequiredService<PostgresTransactionContext>();
        IDbTransactionContext firstContextInterface = firstScope.ServiceProvider.GetRequiredService<IDbTransactionContext>();
        IUnitOfWork firstUnitOfWork = firstScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        NpgsqlDataSource firstScopeDataSource = firstScope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        Assert.Same(firstContext, firstContextInterface);
        Assert.Same(firstContextInterface, firstScope.ServiceProvider.GetRequiredService<IDbTransactionContext>());
        Assert.IsType<PostgresUnitOfWork>(firstUnitOfWork);
        Assert.Same(firstUnitOfWork, firstScope.ServiceProvider.GetRequiredService<IUnitOfWork>());
        Assert.Same(rootDataSource, firstScopeDataSource);

        // В другом scope контекст и UnitOfWork другие, а источник данных остаётся общим singleton.
        PostgresTransactionContext secondContext = secondScope.ServiceProvider.GetRequiredService<PostgresTransactionContext>();
        IDbTransactionContext secondContextInterface = secondScope.ServiceProvider.GetRequiredService<IDbTransactionContext>();
        IUnitOfWork secondUnitOfWork = secondScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        NpgsqlDataSource secondScopeDataSource = secondScope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        Assert.NotSame(firstContext, secondContext);
        Assert.Same(secondContext, secondContextInterface);
        Assert.NotSame(firstUnitOfWork, secondUnitOfWork);
        Assert.Same(rootDataSource, secondScopeDataSource);
    }

    /// <summary>
    /// Проверяет, что разрешённые из scope UnitOfWork и контекст позволяют выполнить SELECT 1, зафиксировать и освободить транзакцию.
    /// </summary>
    [Fact]
    public async Task Scope_WithUnitOfWork_ExecutesSelectOneCommitsAndReleasesTransaction()
    {
        // Поднимаем хост и берём UnitOfWork с контекстом из одной области DI.
        using var factory = new WebApiTestFactory(_fixture.ConnectionString);
        using IServiceScope scope = factory.Services.CreateScope();
        IUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        IDbTransactionContext transactionContext = scope.ServiceProvider.GetRequiredService<IDbTransactionContext>();

        // Открываем общую транзакцию через UnitOfWork и проверяем, что контекст отдаёт ту же пару.
        await using ITransactionScope transactionScope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        DbConnection connection = transactionContext.Connection;
        DbTransaction transaction = transactionContext.Transaction;
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Same(connection, transaction.Connection);

        // Выполняем SELECT 1 на соединении и в транзакции, которые опубликовал контекст.
        await using (var command = new NpgsqlCommand("SELECT 1", (NpgsqlConnection)connection, (NpgsqlTransaction)transaction))
        {
            object? result = await command.ExecuteScalarAsync(CancellationToken.None);
            Assert.Equal(1, Assert.IsType<int>(result));
        }

        // Фиксируем и освобождаем область: после Dispose соединение закрыто, а контекст не отдаёт пару.
        await transactionScope.CommitAsync(CancellationToken.None);
        await transactionScope.DisposeAsync();
        Assert.Equal(ConnectionState.Closed, connection.State);
        PostgresTransactionException noActiveTransaction = Assert.Throws<PostgresTransactionException>(() =>
        {
            // После освобождения области соединение недоступно.
            _ = transactionContext.Connection;
        });
        Assert.Equal(PostgresTransactionErrorCode.NoActiveTransaction, noActiveTransaction.Code);
    }
}

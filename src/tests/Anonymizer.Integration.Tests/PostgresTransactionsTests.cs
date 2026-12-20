using System.Data;

using Anonymizer.BuildingBlocks.Persistence;
using Anonymizer.Infrastructure.Postgres;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет жизненный цикл транзакций PostgreSQL и совместную работу сырого Npgsql, EF Core и ADO.NET-контракта Dapper.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresTransactionsTests : IClassFixture<PostgresDatabaseFixture>
{
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Создаёт набор тестов на общей фикстуре с контейнером PostgreSQL.
    /// </summary>
    /// <param name="fixture">Фикстура, поднятая xUnit перед созданием класса.</param>
    public PostgresTransactionsTests(PostgresDatabaseFixture fixture)
    {
        // Проверяем зависимость и сохраняем ссылку для доступа к источнику данных.
        ArgumentNullException.ThrowIfNull(fixture);
        _fixture = fixture;
    }

    /// <summary>
    /// Проверяет, что начало транзакции публикует открытую пару Npgsql и позволяет освободить область.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WhenCalled_ExposesOpenNpgsqlConnectionAndActiveNpgsqlTransaction()
    {
        // Создаём контекст и UnitOfWork, связанные одной будущей парой.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);

        // Открываем область и проверяем реальные типы и связь соединения с транзакцией.
        await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Same(connection, transaction.Connection);
    }
}

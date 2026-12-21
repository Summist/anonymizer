using System.Data;
using System.Data.Common;

using Anonymizer.BuildingBlocks.Persistence;
using Anonymizer.Infrastructure.Postgres;

using Microsoft.EntityFrameworkCore;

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

    /// <summary>
    /// Проверяет, что EF Core и сырой Npgsql на одной паре видят незафиксированные изменения друг друга.
    /// </summary>
    [Fact]
    public async Task TransactionContext_WithEfCoreAndRawNpgsql_SharesUncommittedChanges()
    {
        // Готовим область с общей парой соединения и транзакции.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);

        // Сырой Npgsql вставляет первую строку внутри транзакции.
        await InsertRawAsync(connection, transaction, 101, "raw", CancellationToken.None);

        // EF Core подключается к той же паре и видит строку, вставленную сырым Npgsql.
        await using (TransactionProbeDbContext dbContext = CreateDbContext(transactionContext.Connection))
        {
            await dbContext.Database.UseTransactionAsync(transactionContext.Transaction, CancellationToken.None);
            TransactionProbe rawProbe = await dbContext.Probes.SingleAsync(probe => probe.Id == 101, CancellationToken.None);
            Assert.Equal("raw", rawProbe.Payload);

            // EF Core вставляет вторую строку, которую затем читает сырой Npgsql на том же соединении.
            dbContext.Probes.Add(new TransactionProbe
            {
                Id = 102,
                Payload = "ef"
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await using var rawCountCommand = new NpgsqlCommand(
                "SELECT count(*) FROM anonymizer_integration.transaction_probes WHERE id = 102",
                connection,
                transaction);
            object? efRowCount = await rawCountCommand.ExecuteScalarAsync(CancellationToken.None);
            Assert.Equal(1L, Assert.IsType<long>(efRowCount));
        }

        // Независимое соединение не видит ни одну из строк до фиксации.
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 101, CancellationToken.None));
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 102, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что CommitAsync сохраняет изменения и сырого Npgsql, и EF Core и освобождает соединение.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WithEfCoreAndRawNpgsqlChanges_PersistsBoth()
    {
        // Готовим область и вставляем по строке через каждый способ доступа.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 201, "raw", CancellationToken.None);
        await using (TransactionProbeDbContext dbContext = CreateDbContext(transactionContext.Connection))
        {
            await dbContext.Database.UseTransactionAsync(transactionContext.Transaction, CancellationToken.None);
            dbContext.Probes.Add(new TransactionProbe
            {
                Id = 202,
                Payload = "ef"
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }

        // Фиксируем и освобождаем область, затем проверяем данные новым соединением.
        await scope.CommitAsync(CancellationToken.None);
        await scope.DisposeAsync();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 201, CancellationToken.None));
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 202, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что освобождение без фиксации откатывает обе строки, а повторное освобождение безопасно.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WithoutCommit_RollsBackEfCoreAndRawNpgsqlChangesAndReleasesConnection()
    {
        // Готовим область и две незафиксированные строки.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 301, "raw", CancellationToken.None);
        await using (TransactionProbeDbContext dbContext = CreateDbContext(transactionContext.Connection))
        {
            await dbContext.Database.UseTransactionAsync(transactionContext.Transaction, CancellationToken.None);
            dbContext.Probes.Add(new TransactionProbe
            {
                Id = 302,
                Payload = "ef"
            });
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }

        // Освобождаем область дважды: первый вызов откатывает, второй ничего не делает.
        await scope.DisposeAsync();
        await scope.DisposeAsync();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 301, CancellationToken.None));
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 302, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что повторная фиксация и фиксация после освобождения отклоняются с кодом TransactionAlreadyCompleted.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WhenScopeAlreadyCompleted_ThrowsInvalidOperationException()
    {
        // Открываем область, вставляем строку и успешно фиксируем её.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 401, "raw", CancellationToken.None);
        await scope.CommitAsync(CancellationToken.None);

        // Повторная фиксация уже зафиксированной области должна вернуть типизированную ошибку.
        PostgresTransactionException repeatedCommit = await Assert.ThrowsAsync<PostgresTransactionException>(
            () => scope.CommitAsync(CancellationToken.None));
        Assert.Equal(PostgresTransactionErrorCode.TransactionAlreadyCompleted, repeatedCommit.Code);

        // После освобождения фиксация также запрещена, а данные остаются в базе.
        await scope.DisposeAsync();
        PostgresTransactionException commitAfterDispose = await Assert.ThrowsAsync<PostgresTransactionException>(
            () => scope.CommitAsync(CancellationToken.None));
        Assert.Equal(PostgresTransactionErrorCode.TransactionAlreadyCompleted, commitAfterDispose.Code);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 401, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что вложенное открытие транзакции отклоняется и не ломает текущую область.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WhenTransactionAlreadyActive_ThrowsInvalidOperationExceptionAndKeepsCurrentTransactionUsable()
    {
        // Открываем первую область и запоминаем её пару.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        await using ITransactionScope firstScope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection firstConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction firstTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);

        // Вторая попытка должна получить ошибку вложенности и не подменить контекст.
        PostgresTransactionException nestedError = await Assert.ThrowsAsync<PostgresTransactionException>(
            () => unitOfWork.BeginTransactionAsync(CancellationToken.None));
        Assert.Equal(PostgresTransactionErrorCode.NestedTransactionNotSupported, nestedError.Code);
        Assert.Same(firstConnection, transactionContext.Connection);
        Assert.Same(firstTransaction, transactionContext.Transaction);

        // Первая область остаётся рабочей и может зафиксировать свою строку.
        await InsertRawAsync(firstConnection, firstTransaction, 501, "nested", CancellationToken.None);
        await firstScope.CommitAsync(CancellationToken.None);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 501, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что контекст вне активной области бросает ошибку до начала, после фиксации и после освобождения.
    /// </summary>
    [Fact]
    public async Task TransactionContext_WhenNoTransactionIsActive_ThrowsInvalidOperationException()
    {
        // До начала транзакции контекст ещё не связан ни с одной парой.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        AssertNoActiveTransaction(transactionContext);

        // Сразу после фиксации область завершена, хотя ресурсы ещё не освобождены.
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        await scope.CommitAsync(CancellationToken.None);
        AssertNoActiveTransaction(transactionContext);

        // После освобождения контекст также не должен отдавать старую пару.
        await scope.DisposeAsync();
        AssertNoActiveTransaction(transactionContext);
    }

    /// <summary>
    /// Проверяет, что отменённый токен не оставляет активную область и не мешает следующей транзакции.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WithCanceledToken_ThrowsOperationCanceledExceptionAndLeavesNoActiveTransaction()
    {
        // Заранее отменяем токен и убеждаемся, что область не была создана.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => unitOfWork.BeginTransactionAsync(canceled.Token));
        AssertNoActiveTransaction(transactionContext);

        // Следующая попытка с рабочим токеном должна открыть полноценную транзакцию.
        await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 801, "after-cancel", CancellationToken.None);
        await scope.CommitAsync(CancellationToken.None);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 801, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что отменённая фиксация не сохраняет изменения и оставляет область для отката при освобождении.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WithCanceledToken_ThrowsOperationCanceledExceptionAndDisposeRollsBack()
    {
        // Открываем область, вставляем строку и пытаемся зафиксировать её с отменённым токеном.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 901, "raw", CancellationToken.None);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.CommitAsync(canceled.Token));

        // Освобождение обязано откатить изменения, раз фиксация не состоялась.
        await scope.DisposeAsync();
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 901, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что контекст подходит для Dapper-контракта через IDbConnection, IDbTransaction и IDbCommand.
    /// </summary>
    [Fact]
    public async Task TransactionContext_ForDapperContract_ExposesIdbConnectionAndIdbTransactionAndEnlistsDbCommand()
    {
        // Открываем область и получаем пару только через базовые ADO.NET-интерфейсы.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        IDbConnection dapperConnection = transactionContext.Connection;
        IDbTransaction dapperTransaction = transactionContext.Transaction;
        Assert.Same(dapperConnection, dapperTransaction.Connection);

        // Команда, созданная через IDbConnection, должна участвовать в общей транзакции.
        using (IDbCommand command = dapperConnection.CreateCommand())
        {
            command.Transaction = dapperTransaction;
            command.CommandText = "INSERT INTO anonymizer_integration.transaction_probes (id, payload) VALUES (@id, @payload)";

            IDataParameter idParameter = command.CreateParameter();
            idParameter.ParameterName = "@id";
            idParameter.Value = 1001;
            command.Parameters.Add(idParameter);

            IDataParameter payloadParameter = command.CreateParameter();
            payloadParameter.ParameterName = "@payload";
            payloadParameter.Value = "dapper-contract";
            command.Parameters.Add(payloadParameter);

            Assert.Equal(1, command.ExecuteNonQuery());
        }

        // Фиксируем область и проверяем строку независимым соединением.
        await scope.CommitAsync(CancellationToken.None);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1001, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что после освобождения области тот же UnitOfWork открывает новую транзакцию с новой парой.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_AfterScopeDisposed_StartsNextTransactionOnNewPair()
    {
        // Открываем первую область, фиксируем строку и полностью освобождаем область.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope firstScope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection firstConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction firstTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(firstConnection, firstTransaction, 1101, "first", CancellationToken.None);
        await firstScope.CommitAsync(CancellationToken.None);
        await firstScope.DisposeAsync();

        // Вторая область должна получить новую транзакцию и открытое соединение.
        await using ITransactionScope secondScope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection secondConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction secondTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        Assert.NotSame(firstTransaction, secondTransaction);
        Assert.Equal(ConnectionState.Open, secondConnection.State);
        await InsertRawAsync(secondConnection, secondTransaction, 1102, "second", CancellationToken.None);
        await secondScope.CommitAsync(CancellationToken.None);

        // Обе строки должны остаться в базе после завершения обеих областей.
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1101, CancellationToken.None));
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1102, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что одновременные вызовы DisposeAsync выполняют один откат и завершаются без исключений.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WhenCalledConcurrently_RollsBackOnceAndDoesNotThrow()
    {
        // Открываем область и вставляем строку, которая должна быть откачена ровно один раз.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1201, "concurrent-dispose", CancellationToken.None);

        // Собираем несколько освобождений за одним стартовым сигналом, чтобы они начались одновременно.
        var startSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        const int disposerCount = 8;
        var disposers = new Task[disposerCount];
        for (int i = 0; i < disposers.Length; i++)
        {
            disposers[i] = Task.Run(async () =>
            {
                // Ждём общий сигнал и освобождаем одну и ту же область.
                await startSignal.Task.ConfigureAwait(false);
                await scope.DisposeAsync().ConfigureAwait(false);
            });
        }

        // Все вызовы должны завершиться успешно, а строка — исчезнуть; повторный откат дал бы исключение.
        startSignal.SetResult(true);
        await Task.WhenAll(disposers);
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 1201, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что одновременные вызовы CommitAsync фиксируют транзакцию один раз, а второй получает TransactionAlreadyCompleted.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WhenCalledConcurrently_CommitsOnceAndRejectsOtherCall()
    {
        // Открываем область и вставляем строку для конкурентной фиксации.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        await using ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1301, "concurrent-commit", CancellationToken.None);

        // Две попытки фиксации стартуют одновременно и должны быть сериализованы шлюзом области.
        var startSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        const int committerCount = 2;
        var attempts = new Task<PostgresTransactionException?>[committerCount];
        for (int i = 0; i < attempts.Length; i++)
        {
            attempts[i] = Task.Run(async () =>
            {
                // Ждём общий старт и фиксируем область, запоминая только ожидаемую ошибку проигравшего.
                await startSignal.Task.ConfigureAwait(false);
                try
                {
                    await scope.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    return (PostgresTransactionException?)null;
                }
                catch (PostgresTransactionException exception)
                {
                    return exception;
                }
            });
        }

        // Ровно одна попытка успешна, вторая получает TransactionAlreadyCompleted, данные зафиксированы.
        startSignal.SetResult(true);
        PostgresTransactionException?[] results = await Task.WhenAll(attempts);
        Assert.Single(results, result => result is null);
        PostgresTransactionException failedCommit = Assert.Single(results, result => result is not null)!;
        Assert.Equal(PostgresTransactionErrorCode.TransactionAlreadyCompleted, failedCommit.Code);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1301, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что гонка CommitAsync и DisposeAsync даёт один из двух согласованных исходов без повреждения состояния.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WhenDisposeRunsConcurrently_LeavesConsistentOutcome()
    {
        // Открываем область и вставляем строку, судьба которой зависит от победителя гонки.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1401, "race", CancellationToken.None);

        // Фиксация и освобождение стартуют одновременно; шлюз области выбирает одного победителя.
        var startSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PostgresTransactionException?> commitAttempt = Task.Run(async () =>
        {
            await startSignal.Task.ConfigureAwait(false);
            try
            {
                await scope.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                return (PostgresTransactionException?)null;
            }
            catch (PostgresTransactionException exception)
            {
                return exception;
            }
        });
        var disposeAttempt = Task.Run(async () =>
        {
            await startSignal.Task.ConfigureAwait(false);
            await scope.DisposeAsync().ConfigureAwait(false);
        });

        // Если фиксация успела — данные есть; если освобождение успело — CommitAsync отклонён, данных нет.
        startSignal.SetResult(true);
        PostgresTransactionException? commitFailure = await commitAttempt;
        await disposeAttempt;
        if (commitFailure is not null)
        {
            Assert.Equal(PostgresTransactionErrorCode.TransactionAlreadyCompleted, commitFailure.Code);
        }
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(commitFailure is null ? 1L : 0L, await CountRowsAsync(_fixture.DataSource, 1401, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что серверная ошибка фиксации пробрасывается как есть, область переходит в Faulted и освобождается без повторного отката.
    /// </summary>
    [Fact]
    public async Task CommitAsync_WhenDatabaseRejectsCommit_PropagatesProviderExceptionAndLeavesScopeFaulted()
    {
        // Открываем область и вставляем две строки с одинаковым id: отложенный первичный ключ проверит их только на COMMIT.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1501, "first", CancellationToken.None);
        await InsertRawAsync(connection, transaction, 1501, "second", CancellationToken.None);

        // PostgreSQL отклоняет COMMIT ошибкой уникальности; исходное исключение провайдера не оборачивается.
        PostgresException commitError = await Assert.ThrowsAsync<PostgresException>(
            () => scope.CommitAsync(CancellationToken.None));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, commitError.SqlState);
        AssertNoActiveTransaction(transactionContext);

        // Повторная фиксация после неудачной попытки запрещена отдельным кодом.
        PostgresTransactionException repeatedCommit = await Assert.ThrowsAsync<PostgresTransactionException>(
            () => scope.CommitAsync(CancellationToken.None));
        Assert.Equal(PostgresTransactionErrorCode.TransactionFaulted, repeatedCommit.Code);

        // Освобождение не должно падать из-за повторного отката уже завершённой сервером транзакции.
        await scope.DisposeAsync();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 1501, CancellationToken.None));

        // Слот UnitOfWork освобождён: следующая транзакция открывается и фиксируется.
        await using ITransactionScope nextScope = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection nextConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction nextTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(nextConnection, nextTransaction, 1502, "after-fault", CancellationToken.None);
        await nextScope.CommitAsync(CancellationToken.None);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1502, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что одновременные вызовы BeginTransactionAsync открывают ровно одну область, а второй получает NestedTransactionNotSupported.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WhenCalledConcurrently_OpensExactlyOneScope()
    {
        // Готовим один UnitOfWork и общий стартовый сигнал для двух попыток открыть область.
        var transactionContext = new PostgresTransactionContext();
        var unitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        var startSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts =
            new Task<(ITransactionScope? Scope, PostgresTransactionException? Error)>[2];
        for (int i = 0; i < attempts.Length; i++)
        {
            attempts[i] = Task.Run<(ITransactionScope? Scope, PostgresTransactionException? Error)>(async () =>
            {
                // Обе попытки ждут общий сигнал и одновременно входят в BeginTransactionAsync.
                await startSignal.Task.ConfigureAwait(false);
                try
                {
                    ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None).ConfigureAwait(false);
                    return (scope, (PostgresTransactionException?)null);
                }
                catch (PostgresTransactionException exception)
                {
                    return ((ITransactionScope?)null, exception);
                }
            });
        }

        // Ровно одна попытка должна получить область, вторая — типизированную ошибку вложенности.
        startSignal.SetResult(true);
        (ITransactionScope? Scope, PostgresTransactionException? Error)[] results = await Task.WhenAll(attempts);
        ITransactionScope winnerScope = Assert.Single(results, result => result.Scope is not null).Scope!;
        PostgresTransactionException failure = Assert.Single(results, result => result.Error is not null).Error!;
        Assert.Equal(PostgresTransactionErrorCode.NestedTransactionNotSupported, failure.Code);

        // Победитель получает рабочую пару и может зафиксировать строку.
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1601, "concurrent-begin", CancellationToken.None);
        await winnerScope.CommitAsync(CancellationToken.None);
        await winnerScope.DisposeAsync();
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1601, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что второй UnitOfWork с тем же контекстом получает NestedTransactionNotSupported и освобождает свой слот.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WhenContextAlreadyAttached_ThrowsNestedTransactionNotSupported()
    {
        // Два UnitOfWork используют один контекст: одновременно связать его с двумя областями нельзя.
        var transactionContext = new PostgresTransactionContext();
        var firstUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        var secondUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope firstScope = await firstUnitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection firstConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction firstTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);

        // Второй UnitOfWork успевает открыть свои ресурсы, но Attach в занятый контекст отклоняется.
        PostgresTransactionException attachError = await Assert.ThrowsAsync<PostgresTransactionException>(
            () => secondUnitOfWork.BeginTransactionAsync(CancellationToken.None));
        Assert.Equal(PostgresTransactionErrorCode.NestedTransactionNotSupported, attachError.Code);
        Assert.Same(firstConnection, transactionContext.Connection);
        Assert.Same(firstTransaction, transactionContext.Transaction);

        // Первая область не повреждена и фиксирует строку.
        await InsertRawAsync(firstConnection, firstTransaction, 1701, "shared-context", CancellationToken.None);
        await firstScope.CommitAsync(CancellationToken.None);
        await firstScope.DisposeAsync();
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1701, CancellationToken.None));

        // После освобождения контекста и слота второй UnitOfWork может открыть собственную область.
        await using ITransactionScope secondScope = await secondUnitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection secondConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction secondTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(secondConnection, secondTransaction, 1702, "shared-context-second", CancellationToken.None);
        await secondScope.CommitAsync(CancellationToken.None);
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1702, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что освобождение области после ошибки фиксации не снимает пару, уже занятую другой областью того же контекста.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WhenPreviousScopeFaulted_DoesNotDetachNewScopeOnSameContext()
    {
        // Два UnitOfWork используют один контекст: после сбоя фиксации первая область снимает только свою пару.
        var transactionContext = new PostgresTransactionContext();
        var firstUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        var secondUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        ITransactionScope firstScope = await firstUnitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection firstConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction firstTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(firstConnection, firstTransaction, 1801, "first", CancellationToken.None);
        await InsertRawAsync(firstConnection, firstTransaction, 1801, "second", CancellationToken.None);
        await Assert.ThrowsAsync<PostgresException>(() => firstScope.CommitAsync(CancellationToken.None));
        AssertNoActiveTransaction(transactionContext);

        // Вторая область успевает занять освободившийся контекст до освобождения первой области.
        await using ITransactionScope secondScope = await secondUnitOfWork.BeginTransactionAsync(CancellationToken.None);
        NpgsqlConnection secondConnection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction secondTransaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        Assert.NotSame(firstConnection, secondConnection);

        // Освобождение упавшей первой области не должно стереть пару второй области.
        await firstScope.DisposeAsync();
        Assert.Same(secondConnection, transactionContext.Connection);
        Assert.Same(secondTransaction, transactionContext.Transaction);

        // Вторая область остаётся рабочей и фиксирует свою строку; строки упавшей области отсутствуют.
        await InsertRawAsync(secondConnection, secondTransaction, 1802, "second-scope", CancellationToken.None);
        await secondScope.CommitAsync(CancellationToken.None);
        Assert.Equal(0L, await CountRowsAsync(_fixture.DataSource, 1801, CancellationToken.None));
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1802, CancellationToken.None));
    }

    /// <summary>
    /// Проверяет, что одновременные BeginTransactionAsync на двух UnitOfWork с одним контекстом занимают его ровно один раз.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_WhenDifferentUnitOfWorksShareContextConcurrently_AttachesExactlyOneScope()
    {
        // Два UnitOfWork с одним контекстом одновременно пытаются связать его со своей парой.
        var transactionContext = new PostgresTransactionContext();
        var firstUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        var secondUnitOfWork = new PostgresUnitOfWork(_fixture.DataSource, transactionContext);
        var startSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts =
            new Task<(ITransactionScope? Scope, PostgresTransactionException? Error)>[2];
        for (int i = 0; i < attempts.Length; i++)
        {
            // Каждая попытка использует собственный UnitOfWork, но общий контекст.
            PostgresUnitOfWork unitOfWork = i == 0 ? firstUnitOfWork : secondUnitOfWork;
            attempts[i] = Task.Run<(ITransactionScope? Scope, PostgresTransactionException? Error)>(async () =>
            {
                await startSignal.Task.ConfigureAwait(false);
                try
                {
                    ITransactionScope scope = await unitOfWork.BeginTransactionAsync(CancellationToken.None).ConfigureAwait(false);
                    return (scope, (PostgresTransactionException?)null);
                }
                catch (PostgresTransactionException exception)
                {
                    return ((ITransactionScope?)null, exception);
                }
            });
        }

        // Атомарный Attach должен оставить контекст ровно за одной областью, вторая получает ошибку вложенности.
        startSignal.SetResult(true);
        (ITransactionScope? Scope, PostgresTransactionException? Error)[] results = await Task.WhenAll(attempts);
        ITransactionScope winnerScope = Assert.Single(results, result => result.Scope is not null).Scope!;
        PostgresTransactionException failure = Assert.Single(results, result => result.Error is not null).Error!;
        Assert.Equal(PostgresTransactionErrorCode.NestedTransactionNotSupported, failure.Code);

        // Победившая область остаётся единственным владельцем контекста и фиксирует строку.
        NpgsqlConnection connection = Assert.IsType<NpgsqlConnection>(transactionContext.Connection);
        NpgsqlTransaction transaction = Assert.IsType<NpgsqlTransaction>(transactionContext.Transaction);
        await InsertRawAsync(connection, transaction, 1901, "concurrent-shared-context", CancellationToken.None);
        await winnerScope.CommitAsync(CancellationToken.None);
        await winnerScope.DisposeAsync();
        Assert.Equal(1L, await CountRowsAsync(_fixture.DataSource, 1901, CancellationToken.None));
    }

    /// <summary>
    /// Создаёт контекст EF Core, использующий переданное соединение без права владения им.
    /// </summary>
    /// <param name="connection">Открытое соединение области транзакции.</param>
    /// <returns>Новый контекст, готовый к подключению к внешней транзакции.</returns>
    private static TransactionProbeDbContext CreateDbContext(DbConnection connection)
    {
        // UseNpgsql с готовым соединением нужен, чтобы UseTransactionAsync увидел тот же экземпляр.
        DbContextOptions<TransactionProbeDbContext> options = new DbContextOptionsBuilder<TransactionProbeDbContext>()
            .UseNpgsql(connection)
            .Options;

        // Контекст не владеет соединением: освобождать его будет область транзакции.
        return new TransactionProbeDbContext(options);
    }

    /// <summary>
    /// Вставляет строку в тестовую таблицу через сырой Npgsql в указанной транзакции.
    /// </summary>
    /// <param name="connection">Соединение области транзакции.</param>
    /// <param name="transaction">Активная транзакция области.</param>
    /// <param name="id">Идентификатор синтетической строки.</param>
    /// <param name="payload">Синтетическое значение строки.</param>
    /// <param name="cancellationToken">Токен отмены команды.</param>
    /// <returns>Задача выполнения вставки.</returns>
    private static async Task InsertRawAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int id,
        string payload,
        CancellationToken cancellationToken)
    {
        // Создаём команду на общем соединении и явно передаём транзакцию, как это делает Dapper.
        await using var command = new NpgsqlCommand(
            "INSERT INTO anonymizer_integration.transaction_probes (id, payload) VALUES (@id, @payload)",
            connection,
            transaction);

        // Передаём значения параметрами, чтобы не склеивать SQL вручную.
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("payload", payload);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Считает строки с указанным идентификатором через независимое соединение.
    /// </summary>
    /// <param name="dataSource">Источник данных тестовой базы.</param>
    /// <param name="id">Идентификатор синтетической строки.</param>
    /// <param name="cancellationToken">Токен отмены команды.</param>
    /// <returns>Количество строк с указанным идентификатором.</returns>
    private static async Task<long> CountRowsAsync(NpgsqlDataSource dataSource, int id, CancellationToken cancellationToken)
    {
        // Открываем отдельное соединение, чтобы видеть только зафиксированные данные.
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM anonymizer_integration.transaction_probes WHERE id = @id",
            connection);
        command.Parameters.AddWithValue("id", id);

        // Преобразуем результат count(*) к long и не скрываем неожиданный null.
        object? result = await command.ExecuteScalarAsync(cancellationToken);
        return result is long count
            ? count
            : throw new InvalidOperationException("Запрос количества строк не вернул значение типа long.");
    }

    /// <summary>
    /// Проверяет, что оба свойства контекста без активной области бросают NoActiveTransaction.
    /// </summary>
    /// <param name="context">Контекст, находящийся вне активной области транзакции.</param>
    private static void AssertNoActiveTransaction(PostgresTransactionContext context)
    {
        // Соединение не должно отдаваться вне активной области.
        PostgresTransactionException connectionError = Assert.Throws<PostgresTransactionException>(() =>
        {
            // Обращение к свойству должно завершиться типизированной ошибкой.
            _ = context.Connection;
        });
        Assert.Equal(PostgresTransactionErrorCode.NoActiveTransaction, connectionError.Code);

        // Транзакция также не должна отдаваться вне активной области.
        PostgresTransactionException transactionError = Assert.Throws<PostgresTransactionException>(() =>
        {
            // Обращение к свойству должно завершиться типизированной ошибкой.
            _ = context.Transaction;
        });
        Assert.Equal(PostgresTransactionErrorCode.NoActiveTransaction, transactionError.Code);
    }
}

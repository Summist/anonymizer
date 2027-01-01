using Anonymizer.Infrastructure.Inbox;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет дедупликацию и атомарность входящей обработки на реальном PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresInboxStoreTests : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime, IAsyncDisposable
{
    /// <summary>
    /// Изолированный контейнер PostgreSQL для класса тестов.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Уникальная схема текущего сценария, не принадлежащая производственным модулям.
    /// </summary>
    private readonly string _schema = $"inbox_test_{Guid.NewGuid():N}";

    /// <summary>
    /// Общий предел времени сценария, включая ожидание блокировок.
    /// </summary>
    private readonly CancellationTokenSource _limit = new(TimeSpan.FromSeconds(45));

    /// <summary>
    /// Хранилище квитанций текущего тестового модуля.
    /// </summary>
    private readonly PostgresInboxStore _store;

    /// <summary>
    /// Создаёт независимый сценарий в общей тестовой базе.
    /// </summary>
    /// <param name="fixture">Контейнер PostgreSQL.</param>
    public PostgresInboxStoreTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
        _store = new PostgresInboxStore(_schema);
    }

    /// <summary>
    /// Создаёт только тестовые таблицы входящей очереди и бизнес-изменений.
    /// </summary>
    /// <returns>Задача подготовки схемы.</returns>
    public Task InitializeAsync() => CreateSchemaAsync(_schema);

    /// <summary>
    /// Освобождает ограничитель времени. Схемы удаляются вместе с контейнером.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    public async Task DisposeAsync()
    {
        await ((IAsyncDisposable)this).DisposeAsync();
    }

    /// <summary>
    /// Освобождает таймер общего предела времени теста.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    ValueTask IAsyncDisposable.DisposeAsync()
    {
        _limit.Dispose();
        GC.SuppressFinalize(this);

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Подмена события при вставке квитанции прерывает обработку до записи бизнес-изменения.
    /// </summary>
    /// <returns>Задача проверки отката транзакции.</returns>
    [Fact]
    public async Task TryAddAsync_RewrittenEventId_RejectsReceipt()
    {
        // В тестовой схеме имитируем изменение ключа при успешной вставке одной строки.
        await using NpgsqlCommand rewrite = _fixture.DataSource.CreateCommand($"""
            CREATE FUNCTION "{_schema}".rewrite_event() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                NEW.event_id := gen_random_uuid();
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER rewrite_event BEFORE INSERT ON "{_schema}".inbox_messages
                FOR EACH ROW EXECUTE FUNCTION "{_schema}".rewrite_event();
            """);
        await rewrite.ExecuteNonQueryAsync(_limit.Token);

        // Даже одна вставленная строка не подтверждает обработку исходного события.
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeliverAsync(
            _store,
            CreateMessage()));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
    }

    /// <summary>
    /// Квитанция и бизнес-изменение невидимы до фиксации общей транзакции.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_CommittedTransaction_PersistsReceiptAndEffect()
    {
        InboxMessage message = CreateMessage();
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

        Assert.True(await _store.TryAddAsync(
            transaction,
            message,
            _limit.Token));

        await WriteEffectAsync(
            transaction,
            message);

        Assert.Equal((0L, 0L), await ReadCountsAsync());

        await transaction.CommitAsync(_limit.Token);

        Assert.Equal((1L, 1L), await ReadCountsAsync());

        await using NpgsqlCommand read = _fixture.DataSource.CreateCommand(
            $"SELECT event_id, consumer_id, processed_at_utc FROM \"{_schema}\".inbox_messages");
        await using NpgsqlDataReader reader = await read.ExecuteReaderAsync(_limit.Token);

        Assert.True(await reader.ReadAsync(_limit.Token));
        Assert.Equal(message.EventId, reader.GetGuid(0));
        Assert.Equal(message.ConsumerId, reader.GetString(1));
        Assert.Equal(message.ProcessedAtUtc, reader.GetFieldValue<DateTimeOffset>(2));
        Assert.False(await reader.ReadAsync(_limit.Token));
    }

    /// <summary>
    /// Повтор уже принятого события не создаёт вторую квитанцию и не нарушает транзакцию.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_SequentialDuplicate_DoesNotApplyEffectTwice()
    {
        InboxMessage message = CreateMessage();

        Assert.True(await DeliverAsync(
            _store,
            message));
        Assert.False(await DeliverAsync(
            _store,
            message));

        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Конкурирующая доставка ждёт завершения владельца ключа и пропускает зафиксированный дубль.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_ConcurrentDuplicate_OnlyWinnerAppliesEffect()
    {
        InboxMessage message = CreateMessage();
        await using NpgsqlConnection firstConnection = await OpenAsync();
        await using NpgsqlConnection secondConnection = await OpenAsync();
        await using NpgsqlTransaction first = await firstConnection.BeginTransactionAsync(_limit.Token);
        await using NpgsqlTransaction second = await secondConnection.BeginTransactionAsync(_limit.Token);

        Assert.True(await _store.TryAddAsync(
            first,
            message,
            _limit.Token));

        await WriteEffectAsync(
            first,
            message);
        Task<bool> contender = _store.TryAddAsync(
            second,
            message,
            _limit.Token);

        try
        {
            // Наблюдаем реальное ожидание блокировки PostgreSQL, а не случайную задержку потока.
            await WaitForLockAsync(
                secondConnection.ProcessID,
                contender);

            Assert.Equal((0L, 0L), await ReadCountsAsync());
        }
        finally
        {
            await first.CommitAsync(_limit.Token);
        }

        Assert.False(await contender);

        await second.CommitAsync(_limit.Token);

        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Если победитель откатывается, конкурент получает ключ и выполняет изменение.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_ConcurrentRollback_AllowsWaitingDelivery()
    {
        InboxMessage message = CreateMessage();
        await using NpgsqlConnection firstConnection = await OpenAsync();
        await using NpgsqlConnection secondConnection = await OpenAsync();
        await using NpgsqlTransaction first = await firstConnection.BeginTransactionAsync(_limit.Token);
        await using NpgsqlTransaction second = await secondConnection.BeginTransactionAsync(_limit.Token);

        Assert.True(await _store.TryAddAsync(
            first,
            message,
            _limit.Token));

        await WriteEffectAsync(
            first,
            message);
        Task<bool> contender = _store.TryAddAsync(
            second,
            message,
            _limit.Token);

        try
        {
            await WaitForLockAsync(
                secondConnection.ProcessID,
                contender);
        }
        finally
        {
            await first.RollbackAsync(_limit.Token);
        }

        Assert.True(await contender);

        await WriteEffectAsync(
            second,
            message);
        await second.CommitAsync(_limit.Token);

        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Другие события и другие получатели не блокируются захваченным ключом.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_DifferentKeys_CanCommitIndependently()
    {
        InboxMessage message = CreateMessage();
        var otherConsumer = InboxMessage.Create(
            message.EventId,
            "test.second-consumer",
            message.ProcessedAtUtc);
        InboxMessage otherEvent = CreateMessage();

        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

        Assert.True(await _store.TryAddAsync(
            transaction,
            message,
            _limit.Token));

        await WriteEffectAsync(
            transaction,
            message);

        Assert.True(await DeliverAsync(
            _store,
            otherConsumer));
        Assert.True(await DeliverAsync(
            _store,
            otherEvent));
        Assert.Equal((2L, 2L), await ReadCountsAsync());

        await transaction.CommitAsync(_limit.Token);

        Assert.Equal((3L, 3L), await ReadCountsAsync());
    }

    /// <summary>
    /// Ошибка бизнес-обработки после записи квитанции не оставляет ложного подтверждения.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_HandlerFailure_RollsBackReceiptAndEffect()
    {
        InboxMessage message = CreateMessage();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using NpgsqlConnection connection = await OpenAsync();
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

            Assert.True(await _store.TryAddAsync(
                transaction,
                message,
                _limit.Token));

            await WriteEffectAsync(
                transaction,
                message);

            throw new InvalidOperationException("Синтетический сбой получателя.");
        });

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await DeliverAsync(
            _store,
            message));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Отмена ожидающей конкурентной доставки не оставляет квитанции и не отменяет другую транзакцию.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_CancellationWhileWaiting_AllowsRecovery()
    {
        InboxMessage message = CreateMessage();
        await using NpgsqlConnection firstConnection = await OpenAsync();
        await using NpgsqlConnection secondConnection = await OpenAsync();
        await using NpgsqlTransaction first = await firstConnection.BeginTransactionAsync(_limit.Token);
        await using NpgsqlTransaction second = await secondConnection.BeginTransactionAsync(_limit.Token);

        Assert.True(await _store.TryAddAsync(
            first,
            message,
            _limit.Token));

        await WriteEffectAsync(
            first,
            message);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_limit.Token);
        Task<bool> contender = _store.TryAddAsync(
            second,
            message,
            cancellation.Token);

        try
        {
            await WaitForLockAsync(
                secondConnection.ProcessID,
                contender);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => contender);
            await second.RollbackAsync(_limit.Token);
        }
        finally
        {
            await first.RollbackAsync(_limit.Token);
        }

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await DeliverAsync(
            _store,
            message));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Ошибка SQL при обработке не фиксирует квитанцию даже после записи бизнес-изменения.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_BusinessSqlError_RollsBackBothWrites()
    {
        InboxMessage message = CreateMessage();

        await using (NpgsqlConnection connection = await OpenAsync())
        await using (NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token))
        {
            Assert.True(await _store.TryAddAsync(
                transaction,
                message,
                _limit.Token));

            await WriteEffectAsync(
                transaction,
                message);
            await using var broken = new NpgsqlCommand(
                "SELECT 1 / 0",
                connection,
                transaction);
            PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
                broken.ExecuteNonQueryAsync(_limit.Token));

            Assert.Equal(PostgresErrorCodes.DivisionByZero, exception.SqlState);
        }

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await DeliverAsync(
            _store,
            message));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Отмена между бизнес-изменением и фиксацией откатывает обе записи.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_CancellationAfterWrites_RollsBackBothWrites()
    {
        InboxMessage message = CreateMessage();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_limit.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using NpgsqlConnection connection = await OpenAsync();
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

            Assert.True(await _store.TryAddAsync(
                transaction,
                message,
                cancellation.Token));

            await WriteEffectAsync(
                transaction,
                message);
            await cancellation.CancelAsync();

            cancellation.Token.ThrowIfCancellationRequested();

            await transaction.CommitAsync(cancellation.Token);
        });

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await DeliverAsync(
            _store,
            message));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Разные схемы хранят независимые квитанции даже для одинаковой пары идентификаторов.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_DifferentSchemas_KeepReceiptsIndependent()
    {
        string otherSchema = _schema + "_other";
        await CreateSchemaAsync(otherSchema);
        var otherStore = new PostgresInboxStore(otherSchema);
        InboxMessage message = CreateMessage();

        Assert.True(await DeliverAsync(
            _store,
            message));

        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

        Assert.True(await otherStore.TryAddAsync(
            transaction,
            message,
            _limit.Token));

        await transaction.CommitAsync(_limit.Token);

        Assert.Equal((1L, 1L), await ReadCountsAsync());
        Assert.Equal((1L, 0L), await ReadCountsAsync(otherSchema));
    }

    /// <summary>
    /// Нарушение постороннего уникального ограничения не считается повтором события.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_UnrelatedConstraintViolation_PropagatesError()
    {
        await using (NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            $"ALTER TABLE \"{_schema}\".inbox_messages ADD UNIQUE (consumer_id)"))
        {
            await command.ExecuteNonQueryAsync(_limit.Token);
        }

        Assert.True(await DeliverAsync(
            _store,
            CreateMessage()));

        PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
            DeliverAsync(
                _store,
                CreateMessage()));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Некорректное имя схемы не может изменить структуру SQL-запроса.
    /// </summary>
    /// <param name="schema">Недопустимое имя схемы.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1module")]
    [InlineData("module.name")]
    [InlineData("module; SELECT 1")]
    [InlineData("module\"")]
    [InlineData("модуль")]
    public void Constructor_WithInvalidSchema_Throws(string schema)
    {
        Assert.Throws<ArgumentException>(() => new PostgresInboxStore(schema));
    }

    /// <summary>
    /// Слишком длинное имя не допускает неявного усечения идентификатора PostgreSQL.
    /// </summary>
    [Fact]
    public void Constructor_WithLongSchema_RejectsTruncation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PostgresInboxStore(new string(
            'a',
            64)));
    }

    /// <summary>
    /// Завершённая транзакция не позволяет случайно записать квитанцию в режиме автокоммита.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_CompletedTransaction_RejectsWrite()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

        await transaction.CommitAsync(_limit.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _store.TryAddAsync(
                transaction,
                CreateMessage(),
                _limit.Token));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
    }

    /// <summary>
    /// Отмена до отправки SQL не добавляет квитанцию в открытую транзакцию.
    /// </summary>
    [Fact]
    public async Task TryAddAsync_PreCanceledToken_DoesNotInsert()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _store.TryAddAsync(
                transaction,
                CreateMessage(),
                cancellation.Token));

        await transaction.CommitAsync(_limit.Token);

        Assert.Equal((0L, 0L), await ReadCountsAsync());
    }

    /// <summary>
    /// Готовит таблицы со составным ключом и отдельной неуникальной таблицей бизнес-эффектов.
    /// </summary>
    private async Task CreateSchemaAsync(string schema)
    {
        // Имена схем генерируются только самим тестом.
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand($"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".inbox_messages (
                event_id uuid NOT NULL,
                consumer_id varchar(200) COLLATE "C" NOT NULL,
                processed_at_utc timestamptz NOT NULL,
                PRIMARY KEY (event_id, consumer_id)
            );
            CREATE TABLE "{schema}".business_effects (
                event_id uuid NOT NULL,
                consumer_id varchar(200) NOT NULL
            );
            """);
        await command.ExecuteNonQueryAsync(_limit.Token);
    }

    /// <summary>
    /// Создаёт тестовую квитанцию с точностью времени PostgreSQL.
    /// </summary>
    private static InboxMessage CreateMessage() =>
        InboxMessage.Create(
            Guid.CreateVersion7(),
            "test.consumer",
            DateTimeOffset.UnixEpoch);

    /// <summary>
    /// Открывает независимое соединение тестового модуля.
    /// </summary>
    private ValueTask<NpgsqlConnection> OpenAsync() => _fixture.DataSource.OpenConnectionAsync(_limit.Token);

    /// <summary>
    /// Выполняет условное бизнес-изменение внутри той же транзакции, что и квитанция.
    /// </summary>
    private async Task<bool> DeliverAsync(
        PostgresInboxStore store,
        InboxMessage message)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(_limit.Token);

        bool inserted = await store.TryAddAsync(
            transaction,
            message,
            _limit.Token);

        if (inserted)
        {
            await WriteEffectAsync(
                transaction,
                message);
        }

        await transaction.CommitAsync(_limit.Token);

        return inserted;
    }

    /// <summary>
    /// Записывает наблюдаемое изменение без уникального ограничения, которое маскировало бы дубли.
    /// </summary>
    private async Task WriteEffectAsync(
        NpgsqlTransaction transaction,
        InboxMessage message)
    {
        await using var command = new NpgsqlCommand(
            $"INSERT INTO \"{_schema}\".business_effects (event_id, consumer_id) VALUES (@event_id, @consumer_id)",
            transaction.Connection,
            transaction);
        command.Parameters.AddWithValue(
            "event_id",
            message.EventId);
        command.Parameters.AddWithValue(
            "consumer_id",
            message.ConsumerId);
        await command.ExecuteNonQueryAsync(_limit.Token);
    }

    /// <summary>
    /// Читает только зафиксированные данные через независимое соединение.
    /// </summary>
    private async Task<(long Receipts, long Effects)> ReadCountsAsync(string? schema = null)
    {
        schema ??= _schema;
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            $"SELECT (SELECT count(*) FROM \"{schema}\".inbox_messages), (SELECT count(*) FROM \"{schema}\".business_effects)");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(_limit.Token);

        Assert.True(await reader.ReadAsync(_limit.Token));

        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>
    /// Дожидается подтверждённой сервером блокировки конкурирующей транзакции.
    /// </summary>
    private async Task WaitForLockAsync(
        int processId,
        Task contender)
    {
        while (!contender.IsCompleted)
        {
            await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid = @pid AND wait_event_type = 'Lock')");
            command.Parameters.AddWithValue(
                "pid",
                processId);

            if (await command.ExecuteScalarAsync(_limit.Token) is true)
            {
                return;
            }

            await Task.Delay(
                TimeSpan.FromMilliseconds(20),
                _limit.Token);
        }

        Assert.Fail("Конкурирующая вставка завершилась до снятия блокировки первого владельца ключа.");
    }
}

using Anonymizer.Infrastructure.Inbox;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет атомарную обработку получателя, включая реальные записи EF Core в общей транзакции.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresInboxProcessorTests : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime, IAsyncDisposable
{
    /// <summary>
    /// Контейнер PostgreSQL.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Отдельная схема текущего теста.
    /// </summary>
    private readonly string _schema = $"inbox_processor_{Guid.NewGuid():N}";

    /// <summary>
    /// Предел времени сценария.
    /// </summary>
    private readonly CancellationTokenSource _limit = new(TimeSpan.FromSeconds(45));

    /// <summary>
    /// Управляемые часы для проверки момента успешной обработки.
    /// </summary>
    private readonly TestClock _timeProvider = new();

    /// <summary>
    /// Проверяемый процессор.
    /// </summary>
    private readonly PostgresInboxProcessor _processor;

    /// <summary>
    /// Стабильный идентификатор тестового обработчика.
    /// </summary>
    private const string ConsumerId = "test.processor.v1";

    /// <summary>
    /// Создаёт независимый сценарий.
    /// </summary>
    public PostgresInboxProcessorTests(PostgresDatabaseFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
        _processor = new PostgresInboxProcessor(
            new PostgresInboxStore(_schema),
            _timeProvider);
    }

    /// <summary>
    /// Подготавливает таблицы с уникальным ключом Inbox и отложенным внешним ключом бизнес-данных.
    /// </summary>
    public async Task InitializeAsync()
    {
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand($"""
            CREATE SCHEMA "{_schema}";
            CREATE TABLE "{_schema}".inbox_messages (
                event_id uuid NOT NULL,
                consumer_id varchar(200) COLLATE "C" NOT NULL,
                processed_at_utc timestamptz NOT NULL,
                PRIMARY KEY (event_id, consumer_id)
            );
            CREATE TABLE "{_schema}".guards (id integer PRIMARY KEY);
            INSERT INTO "{_schema}".guards VALUES (1);
            CREATE TABLE "{_schema}".business_effects (
                id uuid PRIMARY KEY,
                event_id uuid NOT NULL,
                guard_id integer NOT NULL DEFAULT 1 REFERENCES "{_schema}".guards(id) DEFERRABLE INITIALLY DEFERRED
            );
            """);
        await command.ExecuteNonQueryAsync(_limit.Token);
    }

    /// <summary>
    /// Освобождает ресурсы сценария.
    /// </summary>
    public async Task DisposeAsync() => await ((IAsyncDisposable)this).DisposeAsync();

    /// <summary>
    /// Освобождает ограничитель времени.
    /// </summary>
    ValueTask IAsyncDisposable.DisposeAsync()
    {
        _limit.Dispose();
        GC.SuppressFinalize(this);

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Успех фиксирует данные и время окончания, повтор не вызывает обработчик.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_SuccessAndDuplicate_ExecutesHandlerOnce()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();
        int calls = 0;

        Assert.True(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            async (transaction, token) =>
        {
            calls++;

            Assert.Equal((0L, 0L), await ReadCountsAsync());

            await WriteEfEffectAsync(
                transaction,
                eventId,
                token);

            Assert.Equal((0L, 0L), await ReadCountsAsync());

            _timeProvider.UtcNow = _timeProvider.UtcNow.AddSeconds(5);
        },
            _limit.Token));

        DateTimeOffset completedAtUtc = _timeProvider.UtcNow;
        _timeProvider.UtcNow = _timeProvider.UtcNow.AddMinutes(1);

        Assert.False(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            (_, _) =>
        {
            calls++;

            return Task.CompletedTask;
        },
            _limit.Token));

        Assert.Equal(1, calls);
        Assert.Equal((1L, 1L), await ReadCountsAsync());
        Assert.Equal(completedAtUtc, await ReadProcessedAtAsync());
    }

    /// <summary>
    /// Подмена получателя при уточнении времени откатывает уже сохранённые бизнес-изменения.
    /// </summary>
    /// <returns>Задача проверки отката и повторной обработки.</returns>
    [Fact]
    public async Task ProcessAsync_RewrittenConsumerId_RollsBackAndAllowsRetry()
    {
        // Изменяем только регистр имени после выполнения бизнес-обработчика.
        await using NpgsqlCommand rewrite = _fixture.DataSource.CreateCommand($"""
            CREATE FUNCTION "{_schema}".rewrite_consumer() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                NEW.consumer_id := upper(NEW.consumer_id);
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER rewrite_consumer BEFORE UPDATE ON "{_schema}".inbox_messages
                FOR EACH ROW EXECUTE FUNCTION "{_schema}".rewrite_consumer();
            """);
        await rewrite.ExecuteNonQueryAsync(_limit.Token);
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();
        int calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _processor.ProcessAsync(
                connection,
                eventId,
                ConsumerId,
                async (transaction, token) =>
            {
                calls++;
                await WriteEfEffectAsync(
                    transaction,
                    eventId,
                    token);
            },
                _limit.Token));

        Assert.Equal(1, calls);
        Assert.Equal((0L, 0L), await ReadCountsAsync());

        // После исправления схемы тот же ключ должен допускать ровно одну обработку.
        await using NpgsqlCommand restore = _fixture.DataSource.CreateCommand(
            $"DROP TRIGGER rewrite_consumer ON \"{_schema}\".inbox_messages");
        await restore.ExecuteNonQueryAsync(_limit.Token);

        Assert.True(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Двойная доставка действительно конкурирует за ключ, но вызывает лишь одного получателя.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ConcurrentDuplicate_ExecutesOnlyOneHandler()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection firstConnection = await OpenAsync();
        await using NpgsqlConnection secondConnection = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;

        Task<bool> first = _processor.ProcessAsync(
            firstConnection,
            eventId,
            ConsumerId,
            async (transaction, token) =>
        {
            Interlocked.Increment(ref calls);
            await WriteEfEffectAsync(
                transaction,
                eventId,
                token);
            entered.SetResult();
            await release.Task.WaitAsync(token);
        },
            _limit.Token);

        Task<bool>? second = null;

        try
        {
            await entered.Task.WaitAsync(_limit.Token);
            second = _processor.ProcessAsync(
                secondConnection,
                eventId,
                ConsumerId,
                (_, _) =>
            {
                Interlocked.Increment(ref calls);

                return Task.CompletedTask;
            },
                _limit.Token);
            await WaitForLockAsync(
                secondConnection.ProcessID,
                second);

            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.Equal((0L, 0L), await ReadCountsAsync());
        }
        finally
        {
            release.TrySetResult();
            await first;

            if (second is not null)
            {
                await second;
            }
        }

        Assert.True(await first);
        Assert.False(await second!);
        Assert.Equal(1, calls);
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Ошибка первой конкурентной попытки освобождает ключ для уже ожидающего получателя.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ConcurrentFailure_WaiterProcessesAfterRollback()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection firstConnection = await OpenAsync();
        await using NpgsqlConnection secondConnection = await OpenAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> first = _processor.ProcessAsync(
            firstConnection,
            eventId,
            ConsumerId,
            async (transaction, token) =>
        {
            await WriteEfEffectAsync(
                transaction,
                eventId,
                token);
            entered.SetResult();
            await release.Task.WaitAsync(token);

            throw new InvalidOperationException("Синтетический сбой первой попытки.");
        },
            _limit.Token);

        Task<bool>? second = null;

        try
        {
            await entered.Task.WaitAsync(_limit.Token);
            second = _processor.ProcessAsync(
                secondConnection,
                eventId,
                ConsumerId,
                (transaction, token) => WriteEfEffectAsync(
                    transaction,
                    eventId,
                    token),
                _limit.Token);
            await WaitForLockAsync(
                secondConnection.ProcessID,
                second);

            Assert.Equal((0L, 0L), await ReadCountsAsync());
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => first);

            if (second is not null)
            {
                await second;
            }
        }

        Assert.True(await second!);
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Исключение после сохранения EF Core откатывает данные и квитанцию, повтор может завершиться.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_HandlerThrowsAfterSaveChanges_RollsBackAndRetries()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _processor.ProcessAsync(
                connection,
                eventId,
                ConsumerId,
                async (transaction, token) =>
            {
                await WriteEfEffectAsync(
                    transaction,
                    eventId,
                    token);

                throw new InvalidOperationException("Синтетический сбой после сохранения.");
            },
                _limit.Token));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token));

        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Если получатель вернулся после отмены, процессор не фиксирует его изменения.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_CanceledAfterHandler_RollsBack()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_limit.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _processor.ProcessAsync(
                connection,
                eventId,
                ConsumerId,
                async (transaction, token) =>
            {
                await WriteEfEffectAsync(
                    transaction,
                    eventId,
                    token);
                await cancellation.CancelAsync();
            },
                cancellation.Token));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token));
        Assert.Equal((1L, 1L), await ReadCountsAsync());
    }

    /// <summary>
    /// Ошибка именно на COMMIT не оставляет ложного подтверждения обработки.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_CommitFails_DoesNotAcknowledgeEvent()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();
        bool callbackCompleted = false;

        PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
            _processor.ProcessAsync(
                connection,
                eventId,
                ConsumerId,
                async (transaction, token) =>
            {
                await using var command = new NpgsqlCommand(
                    $"INSERT INTO \"{_schema}\".business_effects (id, event_id, guard_id) VALUES (@id, @event_id, 2)",
                    transaction.Connection,
                    transaction);
                command.Parameters.AddWithValue(
                    "id",
                    Guid.NewGuid());
                command.Parameters.AddWithValue(
                    "event_id",
                    eventId);
                await command.ExecuteNonQueryAsync(token);
                callbackCompleted = true;
            },
                _limit.Token));

        Assert.True(callbackCompleted);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
        Assert.Equal((0L, 0L), await ReadCountsAsync());
        Assert.True(await _processor.ProcessAsync(
            connection,
            eventId,
            ConsumerId,
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token));
    }

    /// <summary>
    /// Независимые получатели одного события могут использовать отдельные транзакции.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_DifferentConsumers_ProcessesBoth()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection first = await OpenAsync();
        await using NpgsqlConnection second = await OpenAsync();

        Task<bool> a = _processor.ProcessAsync(
            first,
            eventId,
            ConsumerId,
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token);
        Task<bool> b = _processor.ProcessAsync(
            second,
            eventId,
            "test.second.v1",
            (transaction, token) => WriteEfEffectAsync(
                transaction,
                eventId,
                token),
            _limit.Token);

        Assert.All(
            await Task.WhenAll(
                a,
                b),
            result => Assert.True(result));
        Assert.Equal((2L, 2L), await ReadCountsAsync());
    }

    /// <summary>
    /// Отсутствие собственной квитанции перед фиксацией не считается успешной обработкой.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ReceiptDeleted_RollsBackBusinessEffect()
    {
        var eventId = Guid.CreateVersion7();
        await using NpgsqlConnection connection = await OpenAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _processor.ProcessAsync(
                connection,
                eventId,
                ConsumerId,
                async (transaction, token) =>
            {
                await WriteEfEffectAsync(
                    transaction,
                    eventId,
                    token);
                await using var command = new NpgsqlCommand(
                    $"DELETE FROM \"{_schema}\".inbox_messages WHERE event_id = @event_id AND consumer_id = @consumer_id",
                    transaction.Connection,
                    transaction);
                command.Parameters.AddWithValue(
                    "event_id",
                    eventId);
                command.Parameters.AddWithValue(
                    "consumer_id",
                    ConsumerId);
                await command.ExecuteNonQueryAsync(token);
            },
                _limit.Token));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
    }

    /// <summary>
    /// Отменённый до запуска вызов не выполняет бизнес-операцию.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_PreCanceled_DoesNotInvokeHandler()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _processor.ProcessAsync(
                connection,
                Guid.NewGuid(),
                ConsumerId,
                (_, _) =>
            {
                Assert.Fail("Получатель не должен вызываться при отменённой операции.");

                return Task.CompletedTask;
            },
                cancellation.Token));

        Assert.Equal((0L, 0L), await ReadCountsAsync());
    }

    /// <summary>
    /// Открывает принадлежащее тесту независимое соединение.
    /// </summary>
    private ValueTask<NpgsqlConnection> OpenAsync() => _fixture.DataSource.OpenConnectionAsync(_limit.Token);

    /// <summary>
    /// Сохраняет отслеживаемую EF Core сущность в переданной транзакции без самостоятельного коммита.
    /// </summary>
    private async Task WriteEfEffectAsync(
        NpgsqlTransaction transaction,
        Guid eventId,
        CancellationToken token)
    {
        NpgsqlConnection connection = transaction.Connection ?? throw new InvalidOperationException();

        await using (var command = new NpgsqlCommand(
            $"SET LOCAL search_path TO \"{_schema}\"",
            connection,
            transaction))
        {
            await command.ExecuteNonQueryAsync(token);
        }

        DbContextOptions<ReceiverDbContext> options = new DbContextOptionsBuilder<ReceiverDbContext>().UseNpgsql(connection).Options;
        await using var dbContext = new ReceiverDbContext(options);
        await dbContext.Database.UseTransactionAsync(
            transaction,
            token);
        dbContext.Effects.Add(new BusinessEffect { Id = Guid.NewGuid(), EventId = eventId });
        await dbContext.SaveChangesAsync(token);
    }

    /// <summary>
    /// Читает квитанции и эффекты вне транзакции получателя.
    /// </summary>
    private async Task<(long Receipts, long Effects)> ReadCountsAsync()
    {
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            $"SELECT (SELECT count(*) FROM \"{_schema}\".inbox_messages), (SELECT count(*) FROM \"{_schema}\".business_effects)");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(_limit.Token);

        Assert.True(await reader.ReadAsync(_limit.Token));

        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>
    /// Читает время завершения единственной квитанции.
    /// </summary>
    private async Task<DateTimeOffset> ReadProcessedAtAsync()
    {
        await using NpgsqlCommand command = _fixture.DataSource.CreateCommand(
            $"SELECT processed_at_utc FROM \"{_schema}\".inbox_messages");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(_limit.Token);

        Assert.True(await reader.ReadAsync(_limit.Token));

        return reader.GetFieldValue<DateTimeOffset>(0);
    }

    /// <summary>
    /// Подтверждает реальное ожидание конкурентной блокировки на сервере.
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

        Assert.Fail("Конкурирующий получатель завершился до освобождения ключа.");
    }

    /// <summary>
    /// Тестовые управляемые часы.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>
        /// Текущее значение UTC.
        /// </summary>
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UnixEpoch;

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    /// <summary>
    /// EF Core-контекст синтетического принимающего модуля.
    /// </summary>
    private sealed class ReceiverDbContext : DbContext
    {
        /// <summary>
        /// Создаёт контекст с соединением текущей операции.
        /// </summary>
        public ReceiverDbContext(DbContextOptions<ReceiverDbContext> options) : base(options)
        {
        }

        /// <summary>
        /// Отслеживаемые бизнес-изменения.
        /// </summary>
        public DbSet<BusinessEffect> Effects => Set<BusinessEffect>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BusinessEffect>(entity =>
            {
                entity.ToTable("business_effects");
                entity.HasKey(effect => effect.Id);
                entity.Property(effect => effect.Id).HasColumnName("id").ValueGeneratedNever();
                entity.Property(effect => effect.EventId).HasColumnName("event_id");
            });
        }
    }

    /// <summary>
    /// Синтетическая бизнес-сущность. На EventId намеренно нет уникального ограничения.
    /// </summary>
    private sealed class BusinessEffect
    {
        /// <summary>
        /// Идентификатор записи бизнес-изменения.
        /// </summary>
        public Guid Id { get; init; }

        /// <summary>
        /// Идентификатор события, создавшего изменение.
        /// </summary>
        public Guid EventId { get; init; }
    }
}

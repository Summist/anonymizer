using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Inbox;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет сквозную доставку из исходящей очереди Identity в транзакционный Inbox получателя.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityOutboxInboxTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Стабильное имя первого получателя.
    /// </summary>
    private const string FirstConsumer = "test.first.v1";

    /// <summary>
    /// Стабильное имя второго получателя.
    /// </summary>
    private const string SecondConsumer = "test.second.v1";

    /// <summary>
    /// Управляемое время попыток доставки.
    /// </summary>
    private readonly TestClock _timeProvider = new();

    /// <summary>
    /// Политика повторов, не требующая ожидания реальных секунд.
    /// </summary>
    private static readonly OutboxOptions _options = new(
        maxAttempts: 3,
        batchSize: 10,
        pollingInterval: TimeSpan.FromMilliseconds(50),
        retryBaseDelay: TimeSpan.FromSeconds(10),
        retryMaxDelay: TimeSpan.FromMinutes(1),
        processingTimeout: TimeSpan.FromSeconds(15));

    /// <summary>
    /// Создаёт изолированную базу Identity и явный реестр синтетических событий.
    /// </summary>
    /// <param name="fixture">Контейнер PostgreSQL.</param>
    public IdentityOutboxInboxTests(PostgresDatabaseFixture fixture)
        : base(
            fixture,
            services =>
        {
            services.AddSingleton<IIntegrationEventSerializer>(
                new JsonIntegrationEventSerializer(new Dictionary<string, Type>
                {
                    ["test.receiver-event.v1"] = typeof(TestEvent)
                }));
        })
    {
    }

    /// <summary>
    /// При сбое исходящей фиксации событие повторяется, но уже завершённый получатель не вызывается повторно.
    /// </summary>
    [Fact]
    public async Task OutboxCommitFailure_RedeliveryDoesNotRepeatCommittedReceiver()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        await CreateReceiverAsync(
            source,
            "receiver_first");
        int calls = 0;
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _timeProvider.UtcNow,
            "synthetic");

        await using ServiceProvider receivers = CreateReceivers(
            source,
            async (message, transaction, token) =>
        {
            calls++;

            Assert.Equal(integrationEvent, message);

            await WriteEffectAsync(
                "receiver_first",
                transaction,
                message,
                token);
        });

        await PublishAsync(integrationEvent);

        await Assert.ThrowsAsync<InvalidOperationException>(() => DeliverAsync(
            receivers,
            failBeforeCommit: true));

        Assert.Equal(1, calls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));

        OutboxMessage pending = await ReadOutboxAsync(integrationEvent.Id);

        Assert.Null(pending.ProcessedAtUtc);
        Assert.Equal(0, pending.AttemptCount);

        // Новая область диспетчеризации и новый экземпляр адаптера получают тот же исходный идентификатор.
        Assert.True(await DeliverAsync(receivers));
        Assert.False(await DeliverAsync(receivers));

        Assert.Equal(1, calls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));

        OutboxMessage delivered = await ReadOutboxAsync(integrationEvent.Id);

        Assert.NotNull(delivered.ProcessedAtUtc);
        Assert.Equal(1, delivered.AttemptCount);
    }

    /// <summary>
    /// Пропущенная вставка без существующей квитанции оставляет событие в очереди до повтора.
    /// </summary>
    /// <returns>Задача проверки исходящей очереди и данных получателя.</returns>
    [Fact]
    public async Task OutboxSuppressedInsert_RetriesUntilReceiptIsStored()
    {
        // В тестовой схеме подавляем вставку без ошибки и без конфликта ключей.
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        await CreateReceiverAsync(
            source,
            "receiver_first");
        await using NpgsqlCommand suppress = source.CreateCommand("""
            CREATE FUNCTION receiver_first.skip_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RETURN NULL;
            END;
            $$;
            CREATE TRIGGER skip_receipt BEFORE INSERT ON receiver_first.inbox_messages
                FOR EACH ROW EXECUTE FUNCTION receiver_first.skip_receipt();
            """);
        await suppress.ExecuteNonQueryAsync(TestToken);

        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _timeProvider.UtcNow,
            "synthetic");
        int calls = 0;
        await using ServiceProvider receivers = CreateReceivers(
            source,
            async (message, transaction, token) =>
        {
            calls++;
            await WriteEffectAsync(
                "receiver_first",
                transaction,
                message,
                token);
        });

        // Отправитель должен увидеть ошибку, а получатель не должен начать обработку.
        await PublishAsync(integrationEvent);

        Assert.True(await DeliverAsync(receivers));

        OutboxMessage pending = await ReadOutboxAsync(integrationEvent.Id);

        Assert.Null(pending.ProcessedAtUtc);
        Assert.Equal("outbox.dispatch_failed", pending.LastErrorCode);
        Assert.Equal(0, calls);
        Assert.Equal(
            (0L, 0L),
            await ReadCountsAsync(
                source,
                "receiver_first"));

        // Разрешаем вставку и переводим часы на следующую попытку.
        await using NpgsqlCommand restore = source.CreateCommand(
            "DROP TRIGGER skip_receipt ON receiver_first.inbox_messages");
        await restore.ExecuteNonQueryAsync(TestToken);
        _timeProvider.UtcNow = _timeProvider.UtcNow.AddSeconds(10);

        Assert.True(await DeliverAsync(receivers));

        OutboxMessage delivered = await ReadOutboxAsync(integrationEvent.Id);

        Assert.NotNull(delivered.ProcessedAtUtc);
        Assert.Equal(2, delivered.AttemptCount);
        Assert.Equal(1, calls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
    }

    /// <summary>
    /// Если второй модуль падает после записи бизнес-изменения, повтор пропускает первый модуль и повторяет второй.
    /// </summary>
    [Fact]
    public async Task MultipleReceivers_LaterFailureRetriesOnlyUncommittedReceiver()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        await CreateReceiverAsync(
            source,
            "receiver_first");
        await CreateReceiverAsync(
            source,
            "receiver_second");
        int firstCalls = 0;
        int secondCalls = 0;
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _timeProvider.UtcNow,
            "synthetic");

        await using ServiceProvider receivers = CreateReceivers(
            source,
            async (message, transaction, token) =>
            {
                firstCalls++;
                await WriteEffectAsync(
                    "receiver_first",
                    transaction,
                    message,
                    token);
            },
            async (message, transaction, token) =>
            {
                secondCalls++;
                await WriteEffectAsync(
                    "receiver_second",
                    transaction,
                    message,
                    token);

                if (secondCalls == 1)
                {
                    throw new InvalidOperationException("Синтетический сбой второго получателя.");
                }
            });

        await PublishAsync(integrationEvent);

        Assert.True(await DeliverAsync(receivers));

        OutboxMessage pending = await ReadOutboxAsync(integrationEvent.Id);

        Assert.Equal("outbox.dispatch_failed", pending.LastErrorCode);
        Assert.Null(pending.ProcessedAtUtc);
        Assert.Equal(1, pending.AttemptCount);
        Assert.Equal(1, firstCalls);
        Assert.Equal(1, secondCalls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
        Assert.Equal(
            (0L, 0L),
            await ReadCountsAsync(
                source,
                "receiver_second"));
        Assert.False(await DeliverAsync(receivers));

        _timeProvider.UtcNow = _timeProvider.UtcNow.AddSeconds(10);

        Assert.True(await DeliverAsync(receivers));

        Assert.Equal(1, firstCalls);
        Assert.Equal(2, secondCalls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_second"));

        OutboxMessage delivered = await ReadOutboxAsync(integrationEvent.Id);

        Assert.NotNull(delivered.ProcessedAtUtc);
        Assert.Null(delivered.LastErrorCode);
        Assert.Equal(2, delivered.AttemptCount);
    }

    /// <summary>
    /// Один и тот же идентификатор события сохраняется при независимых обработчиках одной схемы.
    /// </summary>
    [Fact]
    public async Task Dispatcher_TwoConsumersInSameSchema_DeduplicatesEachIndependently()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        await CreateReceiverAsync(
            source,
            "receiver_first");
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _timeProvider.UtcNow,
            "synthetic");
        var processor = new PostgresInboxProcessor(
            new PostgresInboxStore("receiver_first"),
            _timeProvider);
        int calls = 0;

        Func<TestEvent, NpgsqlTransaction, CancellationToken, Task> handle = async (message, transaction, token) =>
        {
            calls++;
            await WriteEffectAsync(
                "receiver_first",
                transaction,
                message,
                token);
        };

        var services = new ServiceCollection();
        services.AddScoped<IIntegrationEventHandler<TestEvent>>(_ =>
            new PostgresInboxEventHandler<TestEvent>(
                source,
                processor,
                FirstConsumer,
                handle));
        services.AddScoped<IIntegrationEventHandler<TestEvent>>(_ =>
            new PostgresInboxEventHandler<TestEvent>(
                source,
                processor,
                SecondConsumer,
                handle));
        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            await new IntegrationEventDispatcher(scope.ServiceProvider).DispatchAsync(
                integrationEvent,
                TestToken);
        }

        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            await new IntegrationEventDispatcher(scope.ServiceProvider).DispatchAsync(
                integrationEvent,
                TestToken);
        }

        Assert.Equal(2, calls);
        Assert.Equal(
            (2L, 2L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
    }

    /// <summary>
    /// Отмена получателя не оставляет квитанции и позволяет исходящей очереди повторить доставку.
    /// </summary>
    [Fact]
    public async Task OutboxCancellation_RollsBackReceiverAndAllowsRedelivery()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        await CreateReceiverAsync(
            source,
            "receiver_first");
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _timeProvider.UtcNow,
            "synthetic");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        int calls = 0;
        await using ServiceProvider receivers = CreateReceivers(
            source,
            async (message, transaction, token) =>
        {
            calls++;
            await WriteEffectAsync(
                "receiver_first",
                transaction,
                message,
                token);

            if (calls == 1)
            {
                await cancellation.CancelAsync();
            }
        });

        await PublishAsync(integrationEvent);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DeliverAsync(
            receivers,
            token: cancellation.Token));

        Assert.Equal(
            (0L, 0L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
        Assert.Equal(0, (await ReadOutboxAsync(integrationEvent.Id)).AttemptCount);
        Assert.True(await DeliverAsync(receivers));
        Assert.Equal(2, calls);
        Assert.Equal(
            (1L, 1L),
            await ReadCountsAsync(
                source,
                "receiver_first"));
    }

    /// <summary>
    /// Ошибочный стабильный идентификатор отклоняется ещё при создании адаптера.
    /// </summary>
    [Fact]
    public async Task Constructor_WithInvalidConsumerId_RejectsConfiguration()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        var processor = new PostgresInboxProcessor(
            new PostgresInboxStore("receiver_first"),
            _timeProvider);

        Assert.Throws<ArgumentException>(() =>
            new PostgresInboxEventHandler<TestEvent>(
                source,
                processor,
                "bad consumer",
                (_, _, _) => Task.CompletedTask));
    }

    /// <summary>
    /// Пустой идентификатор события отклоняется независимо от доступности источника соединений.
    /// </summary>
    /// <returns>Задача проверки порядка валидации и подключения.</returns>
    [Fact]
    public async Task HandleAsync_EmptyEventId_RejectsBeforeOpeningConnection()
    {
        // Закрытый источник выявит любую попытку обращения к базе до проверки события.
        var source = NpgsqlDataSource.Create(ConnectionString);
        await source.DisposeAsync();
        var processor = new PostgresInboxProcessor(
            new PostgresInboxStore("receiver_first"),
            _timeProvider);
        var adapter = new PostgresInboxEventHandler<TestEvent>(
            source,
            processor,
            FirstConsumer,
            (_, _, _) => Task.CompletedTask);

        var integrationEvent = new TestEvent(
            Guid.Empty,
            _timeProvider.UtcNow,
            "synthetic");
        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            adapter.HandleAsync(
                integrationEvent,
                TestToken));

        Assert.Equal("eventId", error.ParamName);
    }

    /// <summary>
    /// Отмена перед вызовом адаптера не открывает транзакцию и не вызывает получателя.
    /// </summary>
    [Fact]
    public async Task HandleAsync_PreCanceled_DoesNotCallReceiver()
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString);
        var processor = new PostgresInboxProcessor(
            new PostgresInboxStore("receiver_first"),
            _timeProvider);
        var adapter = new PostgresInboxEventHandler<TestEvent>(
            source,
            processor,
            FirstConsumer,
            (_, _, _) =>
        {
            Assert.Fail("Получатель не должен вызываться после отмены.");

            return Task.CompletedTask;
        });

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            adapter.HandleAsync(
                new TestEvent(
                    Guid.NewGuid(),
                    _timeProvider.UtcNow,
                    "synthetic"),
                cancellation.Token));
    }

    /// <summary>
    /// Регистрирует адаптеры тем же контрактом, который использует обычный диспетчер Outbox.
    /// </summary>
    private ServiceProvider CreateReceivers(
        NpgsqlDataSource source,
        Func<TestEvent, NpgsqlTransaction, CancellationToken, Task> first,
        Func<TestEvent, NpgsqlTransaction, CancellationToken, Task>? second = null)
    {
        var services = new ServiceCollection();
        services.AddScoped<IIntegrationEventHandler<TestEvent>>(_ =>
            new PostgresInboxEventHandler<TestEvent>(
                source,
                new PostgresInboxProcessor(
                    new PostgresInboxStore("receiver_first"),
                    _timeProvider),
                FirstConsumer,
                first));

        if (second is not null)
        {
            services.AddScoped<IIntegrationEventHandler<TestEvent>>(_ =>
                new PostgresInboxEventHandler<TestEvent>(
                    source,
                    new PostgresInboxProcessor(
                        new PostgresInboxStore("receiver_second"),
                        _timeProvider),
                    SecondConsumer,
                    second));
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>
    /// Создаёт отдельную схему синтетического принимающего модуля, не меняя Identity.
    /// </summary>
    private async Task CreateReceiverAsync(
        NpgsqlDataSource source,
        string schema)
    {
        await using NpgsqlCommand command = source.CreateCommand($"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".inbox_messages (
                event_id uuid NOT NULL,
                consumer_id varchar(200) COLLATE "C" NOT NULL,
                processed_at_utc timestamptz NOT NULL,
                PRIMARY KEY (event_id, consumer_id)
            );
            CREATE TABLE "{schema}".business_effects (
                event_id uuid NOT NULL,
                content text NOT NULL
            );
            """);
        await command.ExecuteNonQueryAsync(TestToken);
    }

    /// <summary>
    /// Записывает наблюдаемое изменение без уникального ограничения, которое могло бы скрыть повтор.
    /// </summary>
    private static async Task WriteEffectAsync(
        string schema,
        NpgsqlTransaction transaction,
        TestEvent message,
        CancellationToken token)
    {
        await using var command = new NpgsqlCommand(
            $"INSERT INTO \"{schema}\".business_effects (event_id, content) VALUES (@event_id, @content)",
            transaction.Connection,
            transaction);
        command.Parameters.AddWithValue(
            "event_id",
            message.Id);
        command.Parameters.AddWithValue(
            "content",
            message.Value);
        await command.ExecuteNonQueryAsync(token);
    }

    /// <summary>
    /// Читает подтверждённые квитанции и бизнес-изменения через независимое соединение.
    /// </summary>
    private async Task<(long Receipts, long Effects)> ReadCountsAsync(
        NpgsqlDataSource source,
        string schema)
    {
        await using NpgsqlCommand command = source.CreateCommand(
            $"SELECT (SELECT count(*) FROM \"{schema}\".inbox_messages), (SELECT count(*) FROM \"{schema}\".business_effects)");
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(TestToken);

        Assert.True(await reader.ReadAsync(TestToken));

        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>
    /// Публикует событие обычным транзакционным издателем Identity.
    /// </summary>
    private async Task PublishAsync(IIntegrationEvent integrationEvent)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventPublisher>("identity")
            .PublishAsync(
                integrationEvent,
                TestToken);
        await scope.ServiceProvider.GetRequiredService<IIdentityUnitOfWork>().SaveChangesAsync(TestToken);
    }

    /// <summary>
    /// Выполняет настоящий OutboxProcessor и настоящий диспетчер в новых областях зависимостей.
    /// </summary>
    private async Task<bool> DeliverAsync(
        ServiceProvider receivers,
        bool failBeforeCommit = false,
        CancellationToken? token = null)
    {
        await using AsyncServiceScope senderScope = Services.CreateAsyncScope();
        await using AsyncServiceScope receiverScope = receivers.CreateAsyncScope();

        IOutboxStore store = senderScope.ServiceProvider.GetRequiredKeyedService<IOutboxStore>("identity");

        if (failBeforeCommit)
        {
            store = new FaultingOutboxStore(store);
        }

        var processor = new OutboxProcessor(
            store,
            senderScope.ServiceProvider.GetRequiredService<IIntegrationEventSerializer>(),
            new IntegrationEventDispatcher(receiverScope.ServiceProvider),
            _timeProvider,
            _options);

        return await processor.ProcessNextAsync(token ?? TestToken);
    }

    /// <summary>
    /// Читает исходящее сообщение независимым контекстом Identity.
    /// </summary>
    private async Task<OutboxMessage> ReadOutboxAsync(Guid eventId)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        return await dbContext.OutboxMessages.AsNoTracking().SingleAsync(
            message => message.Id == eventId,
            TestToken);
    }

    /// <summary>
    /// Синтетическое событие с содержимым, которое проходит реальный сериализатор.
    /// </summary>
    private sealed record TestEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc,
        string Value) : IIntegrationEvent;

    /// <summary>
    /// Управляемые часы доставки.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>
        /// Текущий момент обработки.
        /// </summary>
        public DateTimeOffset UtcNow { get; set; } = new(
            2026,
            12,
            28,
            12,
            0,
            0,
            TimeSpan.Zero);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    /// <summary>
    /// Имитирует потерю исходящего подтверждения после успешного вызова получателей, до коммита.
    /// </summary>
    private sealed class FaultingOutboxStore : IOutboxStore
    {
        /// <summary>
        /// Реальное хранилище Identity.
        /// </summary>
        private readonly IOutboxStore _inner;

        /// <summary>
        /// Создаёт обёртку над реальной транзакцией исходящей очереди.
        /// </summary>
        public FaultingOutboxStore(IOutboxStore inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _inner = inner;
        }

        /// <inheritdoc />
        public Task<bool> ProcessNextAsync(
            DateTimeOffset nowUtc,
            Func<OutboxMessage, CancellationToken, Task> process,
            CancellationToken cancellationToken) =>
            _inner.ProcessNextAsync(
                nowUtc,
                async (message, token) =>
            {
                await process(
                    message,
                    token);

                throw new InvalidOperationException("Синтетический сбой до фиксации исходящей транзакции.");
            },
                cancellationToken);
    }
}

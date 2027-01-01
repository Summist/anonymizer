using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json.Serialization;

using Anonymizer.BuildingBlocks.Messaging;
using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.Outbox;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Проверяет доставку исходящих событий Identity, блокировки, повторы и восстановление на PostgreSQL.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Identity Outbox Worker")]
public sealed class IdentityOutboxProcessorTests : IdentityDatabaseTestBase
{
    /// <summary>
    /// Управляемое начальное время обработки.
    /// </summary>
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        28,
        12,
        0,
        0,
        TimeSpan.Zero);

    /// <summary>
    /// Короткая детерминированная политика обработки для тестов.
    /// </summary>
    private static readonly OutboxOptions _options = new(
        maxAttempts: 2,
        batchSize: 10,
        pollingInterval: TimeSpan.FromMilliseconds(50),
        retryBaseDelay: TimeSpan.FromSeconds(10),
        retryMaxDelay: TimeSpan.FromMinutes(1),
        processingTimeout: TimeSpan.FromSeconds(10));

    /// <summary>
    /// Часы конкретной тестовой базы.
    /// </summary>
    private readonly TestTimeProvider _timeProvider;

    /// <summary>
    /// Синтетический обработчик, зарегистрированный через реальный диспетчер.
    /// </summary>
    private readonly RecordingHandler _handler;

    /// <summary>
    /// Создаёт отдельную базу и независимые часы для каждого теста.
    /// </summary>
    /// <param name="fixture">Общий контейнер PostgreSQL.</param>
    public IdentityOutboxProcessorTests(PostgresDatabaseFixture fixture)
        : this(
            fixture,
            new TestTimeProvider(_now),
            new RecordingHandler())
    {
        // Каждый тест получает независимое состояние.
    }

    /// <summary>
    /// Настраивает реальные зависимости, часы и синтетического получателя.
    /// </summary>
    private IdentityOutboxProcessorTests(
        PostgresDatabaseFixture fixture,
        TestTimeProvider timeProvider,
        RecordingHandler handler)
        : base(
            fixture,
            services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.AddSingleton<IIntegrationEventSerializer>(new JsonIntegrationEventSerializer(
                new Dictionary<string, Type>
                {
                    ["test.event.v1"] = typeof(TestEvent),
                    ["test.unhandled.v1"] = typeof(UnhandledEvent)
                }));
            services.AddSingleton<IIntegrationEventHandler<TestEvent>>(handler);
            services.AddLogging();
            services.AddSingleton<RecordingLoggerProvider>();
            services.AddSingleton<ILoggerProvider>(provider => provider.GetRequiredService<RecordingLoggerProvider>());
            services.AddIdentityOutboxWorker(_options);
        })
    {
        // Получатель и время доступны для управления сценариями.
        _timeProvider = timeProvider;
        _handler = handler;
    }

    /// <summary>
    /// Доставленное сообщение фиксируется и не выбирается повторно.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_WithPendingMessage_DispatchesAndMarksProcessed()
    {
        // Сохраняем сообщение в базе, затем обрабатываем его отдельной областью.
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);

        Assert.True(await ProcessNextAsync(TestToken));
        Assert.False(await ProcessNextAsync(TestToken));

        OutboxMessage stored = await ReadAsync(integrationEvent.Id);

        Assert.Equal(_now, stored.ProcessedAtUtc);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Null(stored.FailedAtUtc);
        Assert.Null(stored.NextAttemptAtUtc);
        Assert.Equal(integrationEvent.Id, Assert.Single(_handler.Attempts));
    }

    /// <summary>
    /// Два обработчика не захватывают одну строку, но могут доставить разные события параллельно.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_ConcurrentProcessors_SkipLockedWithoutLosingMessages()
    {
        // Первый потребитель удерживает блокировку, пока второй обрабатывает другую строку.
        var firstEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now.AddSeconds(-2));
        var secondEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now.AddSeconds(-1));
        await PublishAsync(firstEvent);
        await PublishAsync(secondEvent);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.OnHandle = async (integrationEvent, token) =>
        {
            if (integrationEvent.Id == firstEvent.Id)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            }
        };

        Task<bool> first = ProcessNextAsync(TestToken);

        try
        {
            await entered.Task.WaitAsync(TestToken);

            Assert.True(await ProcessNextAsync(TestToken));
            Assert.False(await ProcessNextAsync(TestToken));
            Assert.Null((await ReadAsync(firstEvent.Id)).ProcessedAtUtc);
            Assert.NotNull((await ReadAsync(secondEvent.Id)).ProcessedAtUtc);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.True(await first);
        Assert.NotNull((await ReadAsync(firstEvent.Id)).ProcessedAtUtc);
        Assert.Equal(2, _handler.Attempts.Count);
        Assert.Contains(firstEvent.Id, _handler.Attempts);
        Assert.Contains(secondEvent.Id, _handler.Attempts);
    }

    /// <summary>
    /// Временная ошибка планирует повтор, который восстанавливает то же событие.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_TransientFailure_RetriesAfterDelay()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        _handler.OnHandle = (_, _) => throw new InvalidOperationException("synthetic private diagnostic");

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage failed = await ReadAsync(integrationEvent.Id);

        Assert.Equal(1, failed.AttemptCount);
        Assert.Equal(_now.AddSeconds(10), failed.NextAttemptAtUtc);
        Assert.Equal("outbox.dispatch_failed", failed.LastErrorCode);
        Assert.Null(failed.FailedAtUtc);
        Assert.False(await ProcessNextAsync(TestToken));

        // Новый контекст после задержки получает исходный идентификатор, а не новый.
        _handler.OnHandle = (_, _) => Task.CompletedTask;
        _timeProvider.UtcNow = _now.AddSeconds(10);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage delivered = await ReadAsync(integrationEvent.Id);

        Assert.Equal(2, delivered.AttemptCount);
        Assert.NotNull(delivered.ProcessedAtUtc);
        Assert.Null(delivered.LastErrorCode);
        Assert.Equal(2, _handler.Attempts.Count);
        Assert.All(_handler.Attempts, id => Assert.Equal(integrationEvent.Id, id));
    }

    /// <summary>
    /// Постоянная ошибка переводится в окончательный отказ без удаления записи.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_PermanentFailure_MarksDeadLetterAfterLimit()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        _handler.OnHandle = (_, _) => throw new InvalidOperationException("synthetic failure");

        Assert.True(await ProcessNextAsync(TestToken));

        _timeProvider.UtcNow = _now.AddSeconds(10);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage stored = await ReadAsync(integrationEvent.Id);

        Assert.Equal(2, stored.AttemptCount);
        Assert.Equal(_timeProvider.UtcNow, stored.FailedAtUtc);
        Assert.Null(stored.ProcessedAtUtc);
        Assert.Null(stored.NextAttemptAtUtc);

        _timeProvider.UtcNow = _now.AddHours(1);

        Assert.False(await ProcessNextAsync(TestToken));
        Assert.Equal(2, _handler.Attempts.Count);
    }

    /// <summary>
    /// Отмена во время доставки откатывает транзакцию и освобождает строку.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_CancellationDuringHandler_LeavesMessageAvailable()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.OnHandle = async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(
                Timeout.InfiniteTimeSpan,
                token);
        };

        Task<bool> attempt = ProcessNextAsync(cancellation.Token);
        await entered.Task.WaitAsync(TestToken);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt);
        OutboxMessage pending = await ReadAsync(integrationEvent.Id);

        Assert.Equal(0, pending.AttemptCount);
        Assert.Null(pending.ProcessedAtUtc);
        Assert.Null(pending.FailedAtUtc);

        // Независимая операция продолжает доставку после отменённого захвата.
        _handler.OnHandle = (_, _) => Task.CompletedTask;

        Assert.True(await ProcessNextAsync(TestToken));
        Assert.NotNull((await ReadAsync(integrationEvent.Id)).ProcessedAtUtc);
    }

    /// <summary>
    /// Таймаут доставки сохраняется как неудачная попытка с будущим повтором.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_HandlerTimeout_RecordsRetry()
    {
        // Обработчик учитывает отдельный токен дедлайна, не отменяющий транзакцию фиксации.
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        _handler.OnHandle = (_, token) => Task.Delay(
            Timeout.InfiniteTimeSpan,
            token);

        var options = new OutboxOptions(
            2,
            10,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMilliseconds(100));

        Assert.True(await ProcessNextAsync(
            TestToken,
            options));

        OutboxMessage stored = await ReadAsync(integrationEvent.Id);

        Assert.Equal(1, stored.AttemptCount);
        Assert.Null(stored.ProcessedAtUtc);
        Assert.Null(stored.FailedAtUtc);
        Assert.Equal(_now.AddSeconds(10), stored.NextAttemptAtUtc);
    }

    /// <summary>
    /// Сбой между изменением сообщения и фиксацией не оставляет ложную отметку доставки.
    /// </summary>
    [Fact]
    public async Task Store_WithFailureBeforeCommit_RollsBackAndReleasesMessage()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IOutboxStore store = scope.ServiceProvider.GetRequiredKeyedService<IOutboxStore>("identity");

        IIntegrationEventDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IIntegrationEventDispatcher>();

        // Получатель успел обработать событие, но фиксация исходящей очереди прервалась.
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ProcessNextAsync(
            _now,
            async (message, token) =>
        {
            await dispatcher.DispatchAsync(
                integrationEvent,
                token);
            message.MarkAsProcessed(_now);

            throw new InvalidOperationException("synthetic interruption");
        },
            TestToken));

        Assert.Equal(integrationEvent.Id, Assert.Single(_handler.Attempts));
        Assert.Null((await ReadAsync(integrationEvent.Id)).ProcessedAtUtc);

        // Сообщение не потеряно, повтор сохраняет исходный идентификатор.
        Assert.True(await ProcessNextAsync(TestToken));
        Assert.NotNull((await ReadAsync(integrationEvent.Id)).ProcessedAtUtc);
        Assert.Equal(2, _handler.Attempts.Count);
        Assert.All(_handler.Attempts, id => Assert.Equal(integrationEvent.Id, id));
    }

    /// <summary>
    /// Несовпадающий идентификатор сериализованного события изолируется без передачи обработчику.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_WithMismatchedEventId_MarksDeadLetter()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        SerializedIntegrationEvent serialized = scope.ServiceProvider.GetRequiredService<IIntegrationEventSerializer>().Serialize(integrationEvent);
        var id = Guid.CreateVersion7();
        dbContext.OutboxMessages.Add(OutboxMessage.Create(
            id,
            serialized.EventType,
            serialized.Payload,
            _now));
        await dbContext.SaveChangesAsync(TestToken);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage message = await ReadAsync(id);

        Assert.NotNull(message.FailedAtUtc);
        Assert.Equal("outbox.invalid_event", message.LastErrorCode);
        Assert.Empty(_handler.Attempts);
    }

    /// <summary>
    /// Старая версия воркера откладывает неизвестное событие до обновления реестра или исчерпания попыток.
    /// </summary>
    /// <param name="updated">Признак обновления реестра перед второй попыткой.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessNextAsync_UnknownEvent_RetriesUntilRecognizedOrExhausted(bool updated)
    {
        // Издатель уже знает событие, а первая версия воркера ещё нет.
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        var oldRegistry = new JsonIntegrationEventSerializer(new Dictionary<string, Type>());

        Assert.True(await ProcessNextAsync(
            TestToken,
            serializer: oldRegistry));

        OutboxMessage pending = await ReadAsync(integrationEvent.Id);

        Assert.Equal(_now.AddSeconds(10), pending.NextAttemptAtUtc);
        Assert.Null(pending.FailedAtUtc);
        Assert.Equal("outbox.unknown_event_type", pending.LastErrorCode);
        Assert.Equal(1, pending.AttemptCount);
        Assert.Empty(_handler.Attempts);
        Assert.False(await ProcessNextAsync(TestToken));

        // После задержки та же запись доступна воркеру любой из двух версий.
        _timeProvider.UtcNow = _now.AddSeconds(10);

        Assert.True(await ProcessNextAsync(
            TestToken,
            serializer: updated ? null : oldRegistry));

        OutboxMessage result = await ReadAsync(integrationEvent.Id);

        Assert.Equal(2, result.AttemptCount);
        Assert.Null(result.NextAttemptAtUtc);

        if (updated)
        {
            Assert.Equal(_timeProvider.UtcNow, result.ProcessedAtUtc);
            Assert.Null(result.LastErrorCode);
            Assert.Equal(integrationEvent.Id, Assert.Single(_handler.Attempts));
        }
        else
        {
            Assert.Equal(_timeProvider.UtcNow, result.FailedAtUtc);
            Assert.Equal("outbox.unknown_event_type", result.LastErrorCode);
            Assert.Empty(_handler.Attempts);
        }
    }

    /// <summary>
    /// Неожиданный сбой чтения одной записи не блокирует следующую и имеет предел попыток.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_DeserializationFailure_ReleasesQueueAndStopsAtLimit()
    {
        // Первая запись стабильно вызывает ошибку при восстановлении из хранилища.
        var broken = new TestEvent(
            Guid.CreateVersion7(),
            _now.AddSeconds(-1)) { FailOnRead = true };
        var valid = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(broken);
        await PublishAsync(valid);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage pending = await ReadAsync(broken.Id);

        Assert.Equal("outbox.deserialization_failed", pending.LastErrorCode);
        Assert.Equal(_now.AddSeconds(10), pending.NextAttemptAtUtc);
        Assert.Equal(1, pending.AttemptCount);

        // Вторая запись доставляется, пока первая ожидает повтора.
        Assert.True(await ProcessNextAsync(TestToken));
        Assert.NotNull((await ReadAsync(valid.Id)).ProcessedAtUtc);

        _timeProvider.UtcNow = _now.AddSeconds(10);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage failed = await ReadAsync(broken.Id);

        Assert.Equal(_timeProvider.UtcNow, failed.FailedAtUtc);
        Assert.Equal(2, failed.AttemptCount);
        Assert.Null(failed.NextAttemptAtUtc);
        Assert.False(await ProcessNextAsync(TestToken));
        Assert.Equal(valid.Id, Assert.Single(_handler.Attempts));
    }

    /// <summary>
    /// Отсутствие получателя не считается успешной доставкой.
    /// </summary>
    [Fact]
    public async Task ProcessNextAsync_WithoutHandler_DoesNotMarkProcessed()
    {
        var integrationEvent = new UnhandledEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);

        Assert.True(await ProcessNextAsync(TestToken));

        OutboxMessage stored = await ReadAsync(integrationEvent.Id);

        Assert.Null(stored.ProcessedAtUtc);
        Assert.NotNull(stored.NextAttemptAtUtc);
        Assert.Equal(1, stored.AttemptCount);
    }

    /// <summary>
    /// Воркер учитывает исходы попыток и состояние очереди, исключая содержимое событий и ошибок из диагностики.
    /// </summary>
    [Fact]
    public async Task Worker_RecordsMetricsAndSafeFailures()
    {
        // Подготавливаем три исхода в одной пачке, у первой записи уже была неудачная попытка.
        var exhausted = new TestEvent(
            Guid.CreateVersion7(),
            _now) { Value = "payload-marker" };
        await PublishAsync(exhausted);
        _handler.OnHandle = (_, _) => throw new InvalidOperationException("exception-marker");

        Assert.True(await ProcessNextAsync(TestToken));

        _timeProvider.UtcNow = _now.AddSeconds(10);
        var retry = new TestEvent(
            Guid.CreateVersion7(),
            _now.AddSeconds(1)) { Value = "payload-marker" };
        var success = new TestEvent(
            Guid.CreateVersion7(),
            _now.AddSeconds(2));
        await PublishAsync(retry);
        await PublishAsync(success);
        _handler.OnHandle = (item, _) => item.Id == success.Id
            ? Task.CompletedTask
            : throw new InvalidOperationException("exception-marker");

        // Подписываемся до запуска, чтобы увидеть первый снимок очереди и все завершённые попытки.
        var measurements = new ConcurrentQueue<(string Name, double Value, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == "Anonymizer.Outbox")
            {
                source.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, value, tags.ToArray())));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, value, tags.ToArray())));
        listener.Start();

        IHostedService worker = Assert.Single(Services.GetServices<IHostedService>());
        await worker.StartAsync(TestToken);

        try
        {
            while ((await ReadAsync(exhausted.Id)).FailedAtUtc is null)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(50),
                    TestToken);
            }
        }
        finally
        {
            await worker.StopAsync(TestToken);
        }

        // Счётчик не включает пустой опрос. Метки ограничены именем хранилища и исходом.
        Assert.Contains(measurements, item => item.Name == "outbox.pending" && item.Value == 3);
        Assert.Contains(measurements, item => item.Name == "outbox.oldest.age" && item.Value == 10);

        (string Name, double Value, KeyValuePair<string, object?>[] Tags)[] attempts = measurements.Where(item => item.Name == "outbox.attempts").ToArray();

        Assert.Equal(3, attempts.Length);
        Assert.All(attempts, item => Assert.Equal(1, item.Value));
        Assert.Equal(
            ["failed", "processed", "retry"],
            attempts.Select(item => item.Tags.Single(tag => tag.Key == "outcome").Value?.ToString()).Order());
        Assert.Equal(3, measurements.Count(item => item.Name == "outbox.attempt.duration" && item.Value >= 0));
        Assert.All(
            measurements,
            item => Assert.All(
                item.Tags,
                tag =>
            Assert.True(tag is { Key: "store", Value: "IdentityOutboxStore" } or
            { Key: "outcome", Value: "processed" or "retry" or "failed" })));

        // В журнал попадают только технические сведения о двух отказах.
        RecordingLoggerProvider.RecordedLogEntry[] logs = Services.GetRequiredService<RecordingLoggerProvider>().Entries
            .Where(entry => entry.Category.Contains(
                "OutboxWorker",
                StringComparison.Ordinal)).ToArray();

        Assert.Equal(2, logs.Length);
        Assert.Contains(
            logs,
            entry => entry.Level == LogLevel.Warning && entry.Message.Contains(
                retry.Id.ToString(),
                StringComparison.Ordinal));
        Assert.Contains(
            logs,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains(
                exhausted.Id.ToString(),
                StringComparison.Ordinal));
        Assert.All(
            logs,
            entry =>
        {
            Assert.Null(entry.ExceptionText);
            Assert.Contains(
                "outbox.dispatch_failed",
                entry.Message,
                StringComparison.Ordinal);
            Assert.Contains(
                nameof(InvalidOperationException),
                entry.Message,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "payload-marker",
                entry.Message,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "exception-marker",
                entry.Message,
                StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// Неполная регистрация воркера прерывает запуск хоста до первой попытки опроса.
    /// </summary>
    [Fact]
    public async Task Worker_WithoutSerializer_RejectsStartup()
    {
        // Собираем модуль с реальным хранилищем, но пропускаем регистрацию сериализатора.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityModule(ConnectionString);
        services.AddIdentityOutboxWorker(_options);
        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        IHostedService worker = Assert.Single(provider.GetServices<IHostedService>());

        // Ошибка конфигурации должна дойти до вызывающего кода без фоновых повторов.
        try
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.StartAsync(TestToken));

            Assert.Contains(
                nameof(IIntegrationEventSerializer),
                error.Message,
                StringComparison.Ordinal);
        }
        finally
        {
            await worker.StopAsync(TestToken);
        }
    }

    /// <summary>
    /// Реальный зарегистрированный фоновый воркер доставляет сохранённое событие.
    /// </summary>
    [Fact]
    public async Task Worker_ProcessesStoredMessageAndStops()
    {
        var integrationEvent = new TestEvent(
            Guid.CreateVersion7(),
            _now);
        await PublishAsync(integrationEvent);
        IHostedService worker = Assert.Single(Services.GetServices<IHostedService>());
        await worker.StartAsync(TestToken);

        try
        {
            while ((await ReadAsync(integrationEvent.Id)).ProcessedAtUtc is null)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(50),
                    TestToken);
            }
        }
        finally
        {
            await worker.StopAsync(TestToken);
        }

        Assert.Equal(integrationEvent.Id, Assert.Single(_handler.Attempts));
    }

    /// <summary>
    /// Публикует сообщение через зарегистрированный издатель Identity.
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
    /// Запускает обработку в независимой области зависимостей.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены попытки.</param>
    /// <param name="options">Настройки для проверки лимитов.</param>
    /// <param name="serializer">Версия реестра событий для текущей попытки.</param>
    /// <returns>Признак захвата сообщения.</returns>
    private async Task<bool> ProcessNextAsync(
        CancellationToken cancellationToken,
        OutboxOptions? options = null,
        IIntegrationEventSerializer? serializer = null)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        // Позволяем проверить разные версии воркера на одной очереди.
        var processor = new OutboxProcessor(
            scope.ServiceProvider.GetRequiredKeyedService<IOutboxStore>("identity"),
            serializer ?? scope.ServiceProvider.GetRequiredService<IIntegrationEventSerializer>(),
            scope.ServiceProvider.GetRequiredService<IIntegrationEventDispatcher>(),
            _timeProvider,
            options ?? _options);

        return await processor.ProcessNextAsync(cancellationToken);
    }

    /// <summary>
    /// Читает состояние сообщения независимым контекстом.
    /// </summary>
    private async Task<OutboxMessage> ReadAsync(Guid id)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        return await dbContext.OutboxMessages.AsNoTracking().SingleAsync(
            message => message.Id == id,
            TestToken);
    }

    /// <summary>
    /// Синтетическое событие с обработчиком.
    /// </summary>
    private sealed record TestEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc) : IIntegrationEvent, IJsonOnDeserialized
    {
        /// <summary>Синтетическое содержимое для проверки отсутствия данных в журнале.</summary>
        public string? Value { get; init; }

        /// <summary>Признак имитации сбоя чтения.</summary>
        public bool FailOnRead { get; init; }

        /// <summary>
        /// Имитирует ошибку преобразования данных после восстановления объекта.
        /// </summary>
        /// <exception cref="FormatException">Для события запрошена имитация сбоя.</exception>
        void IJsonOnDeserialized.OnDeserialized()
        {
            // Ошибка возникает только при чтении, чтобы запись прошла через обычный издатель.
            if (FailOnRead)
            {
                throw new FormatException("Синтетическая ошибка преобразования.");
            }
        }
    }

    /// <summary>
    /// Событие без зарегистрированного обработчика.
    /// </summary>
    private sealed record UnhandledEvent(
        Guid Id,
        DateTimeOffset OccurredAtUtc) : IIntegrationEvent;

    /// <summary>
    /// Часы для проверки задержек без ожидания реальных секунд.
    /// </summary>
    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; }
        public TestTimeProvider(DateTimeOffset utcNow)
        {
            UtcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    /// <summary>
    /// Управляемый синтетический получатель событий.
    /// </summary>
    private sealed class RecordingHandler : IIntegrationEventHandler<TestEvent>
    {
        public ConcurrentQueue<Guid> Attempts { get; } = new();
        public Func<TestEvent, CancellationToken, Task> OnHandle { get; set; } = (_, _) => Task.CompletedTask;
        public Task HandleAsync(
            TestEvent integrationEvent,
            CancellationToken cancellationToken)
        {
            Attempts.Enqueue(integrationEvent.Id);

            return OnHandle(
                integrationEvent,
                cancellationToken);
        }
    }
}

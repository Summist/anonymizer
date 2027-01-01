using System.Text.Json;

using Anonymizer.BuildingBlocks.Messaging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Обрабатывает одну запись исходящей очереди, фиксируя успех либо безопасную причину сбоя.
/// </summary>
public sealed class OutboxProcessor
{
    /// <summary>
    /// Хранилище исходящей очереди конкретного модуля.
    /// </summary>
    private readonly IOutboxStore _store;

    /// <summary>
    /// Сериализатор интеграционных событий.
    /// </summary>
    private readonly IIntegrationEventSerializer _serializer;

    /// <summary>
    /// Диспетчер зарегистрированных получателей.
    /// </summary>
    private readonly IIntegrationEventDispatcher _dispatcher;

    /// <summary>
    /// Источник времени отбора и фиксации результата.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Настройки времени и повторов.
    /// </summary>
    private readonly OutboxOptions _options;

    /// <summary>
    /// Создаёт процессор для хранилища одного модуля.
    /// </summary>
    /// <param name="store">Хранилище исходящих сообщений.</param>
    /// <param name="serializer">Сериализатор событий.</param>
    /// <param name="dispatcher">Диспетчер событий.</param>
    /// <param name="timeProvider">Источник времени.</param>
    /// <param name="options">Настройки обработки.</param>
    public OutboxProcessor(
        IOutboxStore store,
        IIntegrationEventSerializer serializer,
        IIntegrationEventDispatcher dispatcher,
        TimeProvider timeProvider,
        OutboxOptions options)
    {
        // Проверяем все зависимости до начала обработки.
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);

        _store = store;
        _serializer = serializer;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _options = options;
    }

    /// <summary>
    /// Выполняет одну атомарную попытку доставки доступного сообщения.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены обработки.</param>
    /// <returns>Признак обработки доступной записи.</returns>
    public Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        // Ручная обработка сохраняет исходный контракт и не создаёт инструменты воркера.
        return ProcessNextAsync(
            null,
            cancellationToken);
    }

    /// <summary>
    /// Выполняет попытку и передаёт воркеру только подтверждённый результат.
    /// </summary>
    /// <param name="metrics">Инструменты запущенного воркера, если он участвует в обработке.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <returns>Признак обработки доступной записи.</returns>
    internal async Task<bool> ProcessNextAsync(
        OutboxMetrics? metrics,
        CancellationToken cancellationToken)
    {
        // Состояние ограничено одним вызовом, даже если процессор используется конкурентно.
        cancellationToken.ThrowIfCancellationRequested();

        OutboxMessage? attempted = null;
        string? exceptionType = null;
        long started = _timeProvider.GetTimestamp();

        bool processed = await _store.ProcessNextAsync(
            _timeProvider.GetUtcNow(),
            async (
                message,
                token) =>
            {
                attempted = message;

                exceptionType = await ProcessAsync(
                    message,
                    token);
            },
            cancellationToken);

        // При откате выполнение сюда не доходит, пустой опрос не считается попыткой.
        if (processed && attempted is not null)
        {
            metrics?.RecordAttempt(
                attempted,
                _timeProvider.GetElapsedTime(started),
                exceptionType);
        }

        return processed;
    }

    /// <summary>
    /// Восстанавливает событие и обновляет состояние захваченного сообщения.
    /// </summary>
    /// <param name="message">Захваченное сообщение.</param>
    /// <param name="cancellationToken">Токен отмены транзакции.</param>
    /// <returns>Имя типа исключения или отсутствие исключения.</returns>
    private async Task<string?> ProcessAsync(
        OutboxMessage message,
        CancellationToken cancellationToken)
    {
        // Повреждённое или неизвестное событие не передаём обработчикам.
        IIntegrationEvent integrationEvent;

        try
        {
            integrationEvent = _serializer.Deserialize(
                message.EventType,
                message.Payload);

            if (integrationEvent.Id != message.Id)
            {
                message.RegisterFailure(
                    "outbox.invalid_event",
                    _timeProvider.GetUtcNow(),
                    null);

                return null;
            }
        }
        catch (InvalidOperationException exception) when (_serializer is JsonIntegrationEventSerializer json && !json.IsRegistered(message.EventType))
        {
            // При поэтапном обновлении приложения издатель может опередить воркер.
            cancellationToken.ThrowIfCancellationRequested();

            RegisterFailure(
                message,
                "outbox.unknown_event_type");

            return exception.GetType().Name;
        }
        catch (JsonException exception)
        {
            // Нарушение обязательной структуры события не исправится при повторном чтении.
            cancellationToken.ThrowIfCancellationRequested();

            message.RegisterFailure(
                "outbox.invalid_event",
                _timeProvider.GetUtcNow(),
                null);

            return exception.GetType().Name;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Сбой преобразователя не должен удерживать начало очереди. Отмена хоста по-прежнему откатывает попытку.
            cancellationToken.ThrowIfCancellationRequested();

            RegisterFailure(
                message,
                "outbox.deserialization_failed");

            return exception.GetType().Name;
        }

        // Лимит времени доставки не отменяет всю транзакцию фиксации неудачной попытки.
        using var timeout = new CancellationTokenSource(
            _options.ProcessingTimeout,
            _timeProvider);

        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);

        try
        {
            await _dispatcher.DispatchAsync(
                integrationEvent,
                delivery.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Отмена хоста требует отката, а таймаут доставки или ошибка требуют повтора.
            cancellationToken.ThrowIfCancellationRequested();

            RegisterFailure(
                message,
                "outbox.dispatch_failed");

            return exception.GetType().Name;
        }

        // Отметка успеха сохраняется только после завершения всех получателей.
        cancellationToken.ThrowIfCancellationRequested();

        message.MarkAsProcessed(_timeProvider.GetUtcNow());

        return null;
    }

    /// <summary>
    /// Планирует повтор либо завершает доставку при исчерпании попыток.
    /// </summary>
    /// <param name="message">Захваченное сообщение.</param>
    /// <param name="errorCode">Безопасный код причины отказа.</param>
    private void RegisterFailure(
        OutboxMessage message,
        string errorCode)
    {
        // Считаем задержку от конца попытки, чтобы время обработки её не сокращало.
        DateTimeOffset failedAtUtc = _timeProvider.GetUtcNow();
        int attempt = message.AttemptCount + 1;

        DateTimeOffset? nextAttemptAtUtc = null;

        if (attempt < _options.MaxAttempts)
        {
            TimeSpan delay = OutboxRetryPolicy.GetDelay(
                attempt,
                _options);

            nextAttemptAtUtc = failedAtUtc.Add(delay);
        }

        message.RegisterFailure(
            errorCode,
            failedAtUtc,
            nextAttemptAtUtc);
    }
}

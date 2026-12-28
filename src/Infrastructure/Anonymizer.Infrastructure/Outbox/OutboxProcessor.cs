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
        // Хранилище удерживает блокировку строки в течение вызова обработчика.
        cancellationToken.ThrowIfCancellationRequested();
        return _store.ProcessNextAsync(_timeProvider.GetUtcNow(), ProcessAsync, cancellationToken);
    }

    /// <summary>
    /// Восстанавливает событие и обновляет состояние захваченного сообщения.
    /// </summary>
    /// <param name="message">Захваченное сообщение.</param>
    /// <param name="cancellationToken">Токен отмены транзакции.</param>
    /// <returns>Задача обработки события.</returns>
    private async Task ProcessAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        // Повреждённое или неизвестное событие не передаём обработчикам.
        IIntegrationEvent integrationEvent;

        try
        {
            integrationEvent = _serializer.Deserialize(message.EventType, message.Payload);
            if (integrationEvent.Id != message.Id)
            {
                message.RegisterFailure("outbox.invalid_event", _timeProvider.GetUtcNow(), null);
                return;
            }
        }
        catch (InvalidOperationException) when (_serializer is JsonIntegrationEventSerializer json && !json.IsRegistered(message.EventType))
        {
            // При поэтапном обновлении приложения издатель может опередить воркер.
            cancellationToken.ThrowIfCancellationRequested();
            RegisterFailure(message, "outbox.unknown_event_type");
            return;
        }
        catch (JsonException)
        {
            // Нарушение обязательной структуры события не исправится при повторном чтении.
            cancellationToken.ThrowIfCancellationRequested();
            message.RegisterFailure("outbox.invalid_event", _timeProvider.GetUtcNow(), null);
            return;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Сбой преобразователя не должен удерживать начало очереди. Отмена хоста по-прежнему откатывает попытку.
            cancellationToken.ThrowIfCancellationRequested();
            RegisterFailure(message, "outbox.deserialization_failed");
            return;
        }

        // Лимит времени доставки не отменяет всю транзакцию фиксации неудачной попытки.
        using var timeout = new CancellationTokenSource(_options.ProcessingTimeout, _timeProvider);
        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        try
        {
            await _dispatcher.DispatchAsync(integrationEvent, delivery.Token);
        }
        catch (Exception)
        {
            // Отмена хоста требует отката, а таймаут доставки или ошибка требуют повтора.
            cancellationToken.ThrowIfCancellationRequested();
            RegisterFailure(message, "outbox.dispatch_failed");
            return;
        }

        // Отметка успеха сохраняется только после завершения всех получателей.
        cancellationToken.ThrowIfCancellationRequested();
        message.MarkAsProcessed(_timeProvider.GetUtcNow());
    }

    /// <summary>
    /// Планирует повтор либо завершает доставку при исчерпании попыток.
    /// </summary>
    /// <param name="message">Захваченное сообщение.</param>
    /// <param name="errorCode">Безопасный код причины отказа.</param>
    private void RegisterFailure(OutboxMessage message, string errorCode)
    {
        // Считаем задержку от конца попытки, чтобы время обработки её не сокращало.
        DateTimeOffset failedAtUtc = _timeProvider.GetUtcNow();
        int attempt = message.AttemptCount + 1;
        DateTimeOffset? nextAttemptAtUtc = attempt >= _options.MaxAttempts
            ? null
            : failedAtUtc.Add(OutboxRetryPolicy.GetDelay(attempt, _options));

        message.RegisterFailure(errorCode, failedAtUtc, nextAttemptAtUtc);
    }
}

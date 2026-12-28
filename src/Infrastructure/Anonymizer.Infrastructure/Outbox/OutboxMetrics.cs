using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Собирает метрики одного воркера и регистрирует отказы без содержимого события и текста исключения.
/// </summary>
internal sealed class OutboxMetrics : IDisposable
{
    private static readonly Action<ILogger, Guid, int, string, string, Exception?> _logRetry =
        LoggerMessage.Define<Guid, int, string, string>(
            LogLevel.Warning, new EventId(2, "OutboxRetryScheduled"),
            "Назначен повтор доставки события {MessageId}. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.");

    private static readonly Action<ILogger, Guid, int, string, string, Exception?> _logFailure =
        LoggerMessage.Define<Guid, int, string, string>(
            LogLevel.Error, new EventId(3, "OutboxDeliveryFailed"),
            "Доставка события {MessageId} прекращена. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.");

    private readonly Meter _meter = new("Anonymizer.Outbox");
    private readonly Counter<long> _attempts;
    private readonly Histogram<double> _duration;
    private readonly Gauge<long> _pending;
    private readonly Gauge<double> _oldestAge;
    private readonly KeyValuePair<string, object?> _store;
    private readonly ILogger _logger;

    /// <summary>
    /// Создаёт инструменты для одного модульного хранилища.
    /// </summary>
    /// <param name="store">Имя типа хранилища.</param>
    /// <param name="logger">Журнал воркера.</param>
    internal OutboxMetrics(string store, ILogger logger)
    {
        // Используем только метки с ограниченным числом значений.
        _store = new("store", store);
        _logger = logger;
        _attempts = _meter.CreateCounter<long>("outbox.attempts", "{attempt}");
        _duration = _meter.CreateHistogram<double>("outbox.attempt.duration", "s");
        _pending = _meter.CreateGauge<long>("outbox.pending", "{message}");
        _oldestAge = _meter.CreateGauge<double>("outbox.oldest.age", "s");
    }

    /// <summary>Признак подписки на показатели, для которых нужно отдельное обращение к базе.</summary>
    internal bool QueueEnabled => _pending.Enabled || _oldestAge.Enabled;

    /// <summary>
    /// Публикует снимок незавершённых сообщений, включая отложенные повторы.
    /// </summary>
    /// <param name="count">Количество сообщений.</param>
    /// <param name="oldest">Время возникновения самого старого сообщения или отсутствие записей.</param>
    /// <param name="now">Момент измерения.</param>
    internal void RecordQueue(long count, DateTimeOffset? oldest, DateTimeOffset now)
    {
        // Пустой очереди и событиям с часами впереди соответствует нулевой возраст.
        _pending.Record(count, _store);
        _oldestAge.Record(Math.Max(0, (now - (oldest ?? now)).TotalSeconds), _store);
    }

    /// <summary>
    /// Учитывает попытку после подтверждения транзакции хранилищем.
    /// </summary>
    /// <param name="message">Сообщение с сохранённым состоянием.</param>
    /// <param name="elapsed">Длительность обработки с фиксацией результата.</param>
    /// <param name="exceptionType">Только имя типа исключения, если оно было.</param>
    internal void RecordAttempt(OutboxMessage message, TimeSpan elapsed, string? exceptionType)
    {
        // Идентификатор нужен для поиска отказа в журнале, но не попадает в метки.
        bool failed = message.FailedAtUtc.HasValue;
        string outcome = failed ? "failed" : message.ProcessedAtUtc.HasValue ? "processed" : "retry";
        var tag = new KeyValuePair<string, object?>("outcome", outcome);
        _attempts.Add(1, _store, tag);
        _duration.Record(elapsed.TotalSeconds, _store, tag);

        if (message.LastErrorCode is { } code)
        {
            // В журнал передаём только код, установленный процессором, без исходного исключения.
            (failed ? _logFailure : _logRetry)(_logger, message.Id, message.AttemptCount, code, exceptionType ?? "—", null);
        }
    }

    /// <summary>
    /// Освобождает инструменты после остановки воркера.
    /// </summary>
    public void Dispose()
    {
        // Измерения принадлежат конкретному запуску воркера.
        _meter.Dispose();
    }
}

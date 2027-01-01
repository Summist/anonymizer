using System.Diagnostics.Metrics;

using Anonymizer.Infrastructure.Queues;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

using Microsoft.Extensions.Logging;

namespace Anonymizer.Notifications.Infrastructure.Workers;

/// <summary>
/// Публикует состояние почтовой очереди и результаты сохранённых попыток.
/// </summary>
internal sealed class EmailDeliveryMetrics : IDisposable
{
    private const string Prefix = "notifications.email";

    private static readonly Action<ILogger, Guid, Exception?> _logRetry = LoggerMessage.Define<Guid>(
        LogLevel.Warning,
        new EventId(
            2,
            "EmailRetryScheduled"),
        "Назначена повторная отправка письма {MessageId}.");

    private static readonly Action<ILogger, Guid, Exception?> _logFailure = LoggerMessage.Define<Guid>(
        LogLevel.Error,
        new EventId(
            3,
            "EmailDeliveryStopped"),
        "Отправка письма {MessageId} прекращена.");

    private static readonly Action<ILogger, string, Exception?> _logMeasurementFailure = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(
            4,
            "EmailMeasurementFailed"),
        "Сбой чтения показателей почтовой очереди. Тип ошибки {ExceptionType}.");

    private readonly ILogger _logger;
    private readonly QueueMetrics _queue;
    private readonly Gauge<long> _ready;
    private readonly Gauge<long> _leased;

    /// <summary>
    /// Добавляет к общим показателям очереди число доступных и арендованных писем.
    /// </summary>
    /// <param name="timeProvider">Часы фоновой службы.</param>
    /// <param name="logger">Журнал отказов и сбоев чтения.</param>
    internal EmailDeliveryMetrics(
        TimeProvider timeProvider,
        ILogger logger)
    {
        // Все инструменты живут до остановки одного воркера.
        _logger = logger;
        _queue = new QueueMetrics(
            "Anonymizer.Notifications",
            Prefix,
            timeProvider);
        _ready = _queue.Meter.CreateGauge<long>(
            $"{Prefix}.ready",
            "{message}");
        _leased = _queue.Meter.CreateGauge<long>(
            $"{Prefix}.leased",
            "{message}");
    }

    /// <summary>
    /// Публикует результат попытки по сохранённому состоянию письма.
    /// </summary>
    /// <param name="messageId">Идентификатор письма только для журнала.</param>
    /// <param name="status">Состояние после фиксации.</param>
    /// <param name="elapsed">Время от начала захвата до фиксации результата.</param>
    internal void RecordAttempt(
        Guid messageId,
        EmailMessageStatus status,
        TimeSpan elapsed)
    {
        // Журнал отказов не содержит адреса, текста письма или ответа сервера.
        switch (status)
        {
            case EmailMessageStatus.Sent:
                _queue.RecordAttempt(
                    "sent",
                    elapsed);
                break;

            case EmailMessageStatus.Pending:
                _queue.RecordAttempt(
                    "retry",
                    elapsed);
                _logRetry(
                    _logger,
                    messageId,
                    null);
                break;

            case EmailMessageStatus.Failed:
                _queue.RecordAttempt(
                    "failed",
                    elapsed);
                _logFailure(
                    _logger,
                    messageId,
                    null);
                break;
        }
    }

    /// <summary>
    /// Публикует все показатели состояния по одному снимку перед пачкой писем.
    /// </summary>
    /// <param name="read">Чтение очереди в отдельной области зависимостей.</param>
    /// <param name="stoppingToken">Сигнал остановки службы.</param>
    /// <returns>Задача сбора показателей.</returns>
    internal Task MeasureAsync(
        Func<CancellationToken, Task<EmailQueueSnapshot>> read,
        CancellationToken stoppingToken)
    {
        // Подписка на доступность или аренду также требует чтения очереди.
        return _queue.MeasureAsync(
            async token =>
            {
                EmailQueueSnapshot snapshot = await read(token)
                    .ConfigureAwait(false);
                _queue.RecordQueue(
                    snapshot.Pending,
                    snapshot.OldestCreatedAtUtc);
                _ready.Record(snapshot.Ready);
                _leased.Record(snapshot.Leased);
            },
            type => _logMeasurementFailure(
                _logger,
                type,
                null),
            stoppingToken,
            additionalEnabled: _ready.Enabled || _leased.Enabled);
    }

    /// <summary>
    /// Завершает публикацию показателей почтовой очереди.
    /// </summary>
    public void Dispose()
    {
        // Источник владеет всеми инструментами почтовой очереди.
        _queue.Dispose();
    }
}

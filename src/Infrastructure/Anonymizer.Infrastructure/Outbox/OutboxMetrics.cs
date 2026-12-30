using Anonymizer.Infrastructure.Queues;

using Microsoft.Extensions.Logging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Собирает метрики одного воркера и регистрирует отказы без содержимого события и текста исключения.
/// </summary>
internal sealed class OutboxMetrics : IDisposable
{
    /// <summary>
    /// Подготовленный делегат журналирования назначенного повтора доставки.
    /// </summary>
    private static readonly Action<ILogger, Guid, int, string, string, Exception?> _logRetry =
        LoggerMessage.Define<Guid, int, string, string>(
            LogLevel.Warning,
            new EventId(2, "OutboxRetryScheduled"),
            "Назначен повтор доставки события {MessageId}. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.");

    /// <summary>
    /// Подготовленный делегат журналирования окончательного отказа доставки.
    /// </summary>
    private static readonly Action<ILogger, Guid, int, string, string, Exception?> _logFailure =
        LoggerMessage.Define<Guid, int, string, string>(
            LogLevel.Error,
            new EventId(3, "OutboxDeliveryFailed"),
            "Доставка события {MessageId} прекращена. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.");

    /// <summary>
    /// Журнал текущего воркера, в который записываются безопасные сведения об отказах.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Создаёт инструменты для одного модульного хранилища.
    /// </summary>
    /// <param name="store">Имя типа хранилища.</param>
    /// <param name="logger">Журнал воркера.</param>
    /// <param name="clock">Часы фоновой службы.</param>
    internal OutboxMetrics(string store, ILogger logger, TimeProvider clock)
    {
        // Все хранилища исходящих событий используют общий набор имён.
        Queue = new QueueMetrics(
            "Anonymizer.Outbox",
            "outbox",
            clock,
            store);

        _logger = logger;
    }

    /// <summary>
    /// Показатели очереди текущего хранилища.
    /// </summary>
    internal QueueMetrics Queue { get; }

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

        string outcome = failed
            ? "failed"
            : message.ProcessedAtUtc.HasValue
                ? "processed"
                : "retry";

        Queue.RecordAttempt(outcome, elapsed);

        if (message.LastErrorCode is { } code)
        {
            // В журнал передаём только код, установленный процессором, без исходного исключения.
            (failed ? _logFailure : _logRetry)(
                _logger,
                message.Id,
                message.AttemptCount,
                code,
                exceptionType ?? "—",
                null);
        }
    }

    /// <summary>
    /// Освобождает инструменты после остановки воркера.
    /// </summary>
    public void Dispose()
    {
        // Измерения принадлежат конкретному запуску воркера.
        Queue.Dispose();
    }
}

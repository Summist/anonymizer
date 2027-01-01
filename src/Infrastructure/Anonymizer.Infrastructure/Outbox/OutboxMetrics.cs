using Anonymizer.Infrastructure.Queues;

using Microsoft.Extensions.Logging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Собирает метрики одного воркера и регистрирует отказы без содержимого события и текста исключения.
/// </summary>
internal sealed partial class OutboxMetrics : IDisposable
{
    /// <summary>
    /// Журнал текущего воркера, в который записываются безопасные сведения об отказах.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Создаёт инструменты для одного модульного хранилища.
    /// </summary>
    /// <param name="store">Имя типа хранилища.</param>
    /// <param name="logger">Журнал воркера.</param>
    /// <param name="timeProvider">Часы фоновой службы.</param>
    internal OutboxMetrics(
        string store,
        ILogger logger,
        TimeProvider timeProvider)
    {
        // Все хранилища исходящих событий используют общий набор имён.
        Queue = new QueueMetrics(
            "Anonymizer.Outbox",
            "outbox",
            timeProvider,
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
    internal void RecordAttempt(
        OutboxMessage message,
        TimeSpan elapsed,
        string? exceptionType)
    {
        // Сначала определяем исход попытки по сохранённому состоянию сообщения.
        bool failed = message.FailedAtUtc.HasValue;
        string outcome;

        if (failed)
        {
            outcome = "failed";
        }
        else if (message.ProcessedAtUtc.HasValue)
        {
            outcome = "processed";
        }
        else
        {
            outcome = "retry";
        }

        Queue.RecordAttempt(
            outcome,
            elapsed);

        // Успешная попытка не записывает ошибку в журнал.
        if (message.LastErrorCode is not { } code)
        {
            return;
        }

        // В журнал передаём только безопасные сведения об отказе.
        if (failed)
        {
            LogFailure(
                _logger,
                message.Id,
                message.AttemptCount,
                code,
                exceptionType ?? "—");
        }
        else
        {
            LogRetry(
                _logger,
                message.Id,
                message.AttemptCount,
                code,
                exceptionType ?? "—");
        }
    }

    /// <summary>
    /// Записывает назначенный повтор доставки в журнал.
    /// </summary>
    [LoggerMessage(
        EventId = 2,
        EventName = "OutboxRetryScheduled",
        Level = LogLevel.Warning,
        Message = "Назначен повтор доставки события {MessageId}. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.")]
    private static partial void LogRetry(
        ILogger logger,
        Guid messageId,
        int attempt,
        string errorCode,
        string exceptionType);

    /// <summary>
    /// Записывает окончательный отказ доставки в журнал.
    /// </summary>
    [LoggerMessage(
        EventId = 3,
        EventName = "OutboxDeliveryFailed",
        Level = LogLevel.Error,
        Message = "Доставка события {MessageId} прекращена. Попытка {Attempt}, причина {ErrorCode}, тип ошибки {ExceptionType}.")]
    private static partial void LogFailure(
        ILogger logger,
        Guid messageId,
        int attempt,
        string errorCode,
        string exceptionType);

    /// <summary>
    /// Освобождает инструменты после остановки воркера.
    /// </summary>
    public void Dispose()
    {
        // Измерения принадлежат конкретному запуску воркера.
        Queue.Dispose();
    }
}

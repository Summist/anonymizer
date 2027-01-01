using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Notifications.Infrastructure.Workers;

/// <summary>
/// Периодически освобождает очередь от писем с истёкшим сроком хранения.
/// </summary>
internal sealed partial class EmailCleanupWorker : BackgroundService
{
    /// <summary>
    /// Лимит пачек на один статус за проход.
    /// </summary>
    private const int MaxBatchesPerStatus = 10;

    /// <summary>
    /// Удаление одной пачки завершённых писем.
    /// </summary>
    private readonly EmailMessageCleanup _cleanup;

    /// <summary>
    /// Сроки хранения и параметры запуска.
    /// </summary>
    private readonly EmailCleanupOptions _options;

    /// <summary>
    /// Часы для определения границ хранения и запуска таймера.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Журнал итогов очистки без содержимого писем.
    /// </summary>
    private readonly ILogger<EmailCleanupWorker> _logger;

    /// <summary>
    /// Создаёт службу очистки почтовой очереди.
    /// </summary>
    /// <param name="cleanup">Удаление писем из хранилища.</param>
    /// <param name="options">Проверенные настройки очистки.</param>
    /// <param name="timeProvider">Источник времени.</param>
    /// <param name="logger">Журнал службы.</param>
    public EmailCleanupWorker(
        EmailMessageCleanup cleanup,
        EmailCleanupOptions options,
        TimeProvider timeProvider,
        ILogger<EmailCleanupWorker> logger)
    {
        // Все зависимости действуют в течение всего времени работы службы.
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _cleanup = cleanup;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Выполняет первый проход при запуске и следующие по таймеру.
    /// </summary>
    /// <param name="stoppingToken">Сигнал остановки хоста.</param>
    /// <returns>Задача фонового цикла.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Каждый проход завершается до начала следующего.
        var interval = TimeSpan.FromHours(_options.IntervalHours);
        using var timer = new PeriodicTimer(
            interval,
            _timeProvider);

        do
        {
            try
            {
                await CleanupAsync(stoppingToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // После сбоя повторяем очистку по расписанию без немедленного повтора.
                LogCleanupFailed(exception.GetType().Name);
            }
        }
        while (await timer
            .WaitForNextTickAsync(stoppingToken)
            .ConfigureAwait(false));
    }

    /// <summary>
    /// Вычисляет обе границы хранения на один момент времени.
    /// </summary>
    /// <param name="stoppingToken">Сигнал остановки хоста.</param>
    /// <returns>Задача одного прохода.</returns>
    private async Task CleanupAsync(CancellationToken stoppingToken)
    {
        // Общий срок ограничивает ожидание блокировок и время всех запросов прохода.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset sentBefore = now.AddDays(-_options.SentRetentionDays);
        DateTimeOffset failedBefore = now.AddDays(-_options.FailedRetentionDays);

        int sent = await DeleteExpiredAsync(
            EmailMessageStatus.Sent,
            sentBefore,
            deadline.Token)
            .ConfigureAwait(false);
        int failed = await DeleteExpiredAsync(
            EmailMessageStatus.Failed,
            failedBefore,
            deadline.Token)
            .ConfigureAwait(false);

        if (sent + failed > 0)
        {
            LogCleanupCompleted(
                sent,
                failed);
        }
    }

    /// <summary>
    /// Удаляет ограниченное число пачек одного статуса.
    /// </summary>
    /// <param name="status">Конечное состояние письма.</param>
    /// <param name="cutoff">Граница времени завершения.</param>
    /// <param name="cancellationToken">Отмена прохода.</param>
    /// <returns>Число удалённых писем указанного статуса.</returns>
    private async Task<int> DeleteExpiredAsync(
        EmailMessageStatus status,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        // Неполная пачка завершает обработку этого статуса без лишнего запроса.
        int total = 0;

        for (int batch = 0; batch < MaxBatchesPerStatus; batch++)
        {
            int deleted = await _cleanup
                .DeleteBatchAsync(
                    status,
                    cutoff,
                    _options.BatchSize,
                    cancellationToken)
                .ConfigureAwait(false);

            total += deleted;

            if (deleted < _options.BatchSize)
            {
                break;
            }
        }

        return total;
    }

    /// <summary>
    /// Записывает количество удалённых писем по статусам.
    /// </summary>
    /// <param name="sent">Число отправленных писем.</param>
    /// <param name="failed">Число окончательных отказов.</param>
    [LoggerMessage(
        EventId = 1,
        EventName = "EmailCleanupCompleted",
        Level = LogLevel.Information,
        Message = "Очистка почтовой очереди завершена. Удалено отправленных писем: {Sent}, отказов: {Failed}.")]
    private partial void LogCleanupCompleted(
        int sent,
        int failed);

    /// <summary>
    /// Сообщает о сбое без сохранения текста исключения.
    /// </summary>
    /// <param name="exceptionType">Имя типа исключения.</param>
    [LoggerMessage(
        EventId = 2,
        EventName = "EmailCleanupFailed",
        Level = LogLevel.Error,
        Message = "Сбой очистки почтовой очереди. Тип ошибки {ExceptionType}.")]
    private partial void LogCleanupFailed(string exceptionType);
}

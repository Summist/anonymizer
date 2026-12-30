using Anonymizer.Infrastructure.Queues;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Application.Features.EmailDelivery;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Notifications.Infrastructure.Workers;

/// <summary>
/// Опрашивает очередь писем независимо от доставки интеграционных событий.
/// </summary>
/// <param name="scopes">Области зависимостей отдельных попыток.</param>
/// <param name="clock">Часы фонового цикла.</param>
/// <param name="logger">Журнал технических сбоев.</param>
internal sealed class EmailDeliveryWorker(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<EmailDeliveryWorker> logger) : BackgroundService
{
    private static readonly Action<ILogger, string, Exception?> _logFailure = LoggerMessage.Define<string>(
        LogLevel.Error, new EventId(1, "EmailDeliveryFailed"), "Сбой отправки почты. Тип ошибки {ExceptionType}.");

    /// <summary>
    /// Отправляет до десяти писем за цикл с паузой в одну секунду.
    /// </summary>
    /// <param name="stoppingToken">Сигнал остановки хоста.</param>
    /// <returns>Задача фонового опроса.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Измерения общие для всех пачек, а область зависимостей своя у каждой попытки.
        using var metrics = new EmailDeliveryMetrics(clock, logger);

        await QueuePolling.RunAsync(
            scopes,
            clock,
            10,
            TimeSpan.FromSeconds(1),
            (services, token) => services.GetRequiredService<EmailDeliveryProcessor>()
                .ProcessNextAsync(token, metrics.RecordAttempt),
            type => _logFailure(logger, type, null),
            stoppingToken,
            beforeBatch: token => metrics.MeasureAsync(ReadQueueAsync, token));
    }

    /// <summary>
    /// Читает показатели вне транзакции обработки отдельного письма.
    /// </summary>
    /// <param name="cancellationToken">Отмена чтения или истечение срока измерения.</param>
    /// <returns>Сводные показатели очереди.</returns>
    private async Task<EmailQueueSnapshot> ReadQueueAsync(CancellationToken cancellationToken)
    {
        // Создаём область только по запросу подписчиков на снимок.
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IEmailDeliveryStore store = scope.ServiceProvider.GetRequiredService<IEmailDeliveryStore>();
        return await store.ReadQueueAsync(cancellationToken).ConfigureAwait(false);
    }
}

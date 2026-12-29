using Anonymizer.Infrastructure.Queues;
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
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Служба не удерживает контекст базы данных между попытками.
        return QueuePolling.RunAsync(scopes, clock, 10, TimeSpan.FromSeconds(1),
            static (services, token) => services.GetRequiredService<EmailDeliveryProcessor>().ProcessNextAsync(token),
            type => _logFailure(logger, type, null), stoppingToken);
    }
}

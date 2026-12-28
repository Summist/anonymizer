using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Фоновый процессор исходящей очереди одного модуля.
/// </summary>
/// <typeparam name="TStore">Конкретное хранилище модуля.</typeparam>
public sealed class OutboxWorker<TStore> : BackgroundService
    where TStore : class, IOutboxStore
{
    /// <summary>
    /// Структурированное сообщение об ошибке цикла без содержимого события.
    /// </summary>
    private static readonly Action<ILogger, string, Exception?> _logFailure =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(1, "OutboxCycleFailed"),
            "Сбой цикла Outbox: {ExceptionType}.");

    /// <summary>
    /// Фабрика независимых областей обработки.
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Источник времени.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Настройки обработки очереди.
    /// </summary>
    private readonly OutboxOptions _options;

    /// <summary>
    /// Журнал технических сбоев цикла обработки.
    /// </summary>
    private readonly ILogger<OutboxWorker<TStore>> _logger;

    /// <summary>
    /// Создаёт воркер модуля без захвата scoped-зависимостей.
    /// </summary>
    /// <param name="scopeFactory">Фабрика областей зависимостей.</param>
    /// <param name="timeProvider">Источник времени.</param>
    /// <param name="options">Настройки очереди.</param>
    /// <param name="logger">Журнал цикла обработки.</param>
    public OutboxWorker(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        OutboxOptions options,
        ILogger<OutboxWorker<TStore>> logger)
    {
        // Долгоживущий воркер хранит только безопасные для всего приложения зависимости.
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // После каждой ограниченной пачки ждём следующий цикл, в том числе при сбое БД.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                for (int index = 0; index < _options.BatchSize; index++)
                {
                    stoppingToken.ThrowIfCancellationRequested();

                    // Каждая попытка получает собственные scoped-обработчики.
                    await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                    IServiceProvider services = scope.ServiceProvider;
                    var processor = new OutboxProcessor(
                        services.GetRequiredService<TStore>(),
                        services.GetRequiredService<IIntegrationEventSerializer>(),
                        services.GetRequiredService<IIntegrationEventDispatcher>(),
                        _timeProvider,
                        _options);

                    if (!await processor.ProcessNextAsync(stoppingToken))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Не записываем текст исключения, поскольку он может содержать персональные данные.
                _logFailure(_logger, exception.GetType().Name, null);
            }

            try
            {
                await Task.Delay(_options.PollingInterval, _timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}

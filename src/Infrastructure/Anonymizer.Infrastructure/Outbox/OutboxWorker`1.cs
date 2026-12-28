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
    /// Предупреждение о сбое измерения без остановки доставки.
    /// </summary>
    private static readonly Action<ILogger, string, Exception?> _logMeasurementFailure =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(4, "OutboxMeasurementFailed"),
            "Сбой чтения показателей исходящей очереди. Тип ошибки {ExceptionType}.");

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

    /// <summary>
    /// Проверяет зависимости доставки до начала фонового цикла.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены запуска хоста.</param>
    /// <returns>Задача запуска воркера.</returns>
    /// <exception cref="InvalidOperationException">Не зарегистрирована обязательная зависимость.</exception>
    /// <exception cref="OperationCanceledException">Запуск отменён.</exception>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Отдельная область проверяет фактические фабрики зависимостей без обращения к очереди.
        cancellationToken.ThrowIfCancellationRequested();
        await using (AsyncServiceScope scope = _scopeFactory.CreateAsyncScope())
        {
            _ = CreateProcessor(scope.ServiceProvider);
        }

        // Ошибки конфигурации доходят до хоста до входа в цикл повторов.
        await base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// Собирает процессор из обязательных зависимостей одной области.
    /// </summary>
    /// <param name="services">Сервисы проверочной области или отдельной попытки.</param>
    /// <returns>Процессор исходящего сообщения.</returns>
    /// <exception cref="InvalidOperationException">Отсутствует хранилище, сериализатор или диспетчер.</exception>
    private OutboxProcessor CreateProcessor(IServiceProvider services)
    {
        // Запуск и доставка должны разрешать один и тот же набор сервисов.
        return new OutboxProcessor(
            services.GetRequiredService<TStore>(),
            services.GetRequiredService<IIntegrationEventSerializer>(),
            services.GetRequiredService<IIntegrationEventDispatcher>(),
            _timeProvider,
            _options);
    }

    /// <summary>
    /// Читает показатели модуля с отдельным ограничением времени вне транзакции доставки.
    /// </summary>
    /// <param name="metrics">Инструменты текущего воркера.</param>
    /// <param name="stoppingToken">Токен остановки воркера.</param>
    private async Task RecordQueueAsync(OutboxMetrics metrics, CancellationToken stoppingToken)
    {
        // Ошибка сбора статистики не должна отменять обработку пачки.
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            Func<CancellationToken, Task<(long Count, DateTimeOffset? Oldest)>>? read = scope.ServiceProvider
                .GetKeyedService<Func<CancellationToken, Task<(long Count, DateTimeOffset? Oldest)>>>(typeof(TStore));
            if (read is null)
            {
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5), _timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stoppingToken);
            (long count, DateTimeOffset? oldest) = await read(linked.Token);
            metrics.RecordQueue(count, oldest, _timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Обрабатываем сбой измерения отдельно и не передаём журналу данные запроса.
            _logMeasurementFailure(_logger, exception.GetType().Name, null);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Инструменты и период опроса очереди принадлежат конкретному запуску.
        using var metrics = new OutboxMetrics(typeof(TStore).Name, _logger);
        long? sampledAt = null;

        // После каждой ограниченной пачки ждём следующий цикл, в том числе при сбое БД.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Не опрашиваем всю очередь на каждой попытке или в отсутствие подписчиков.
                if (metrics.QueueEnabled && (sampledAt is null || _timeProvider.GetElapsedTime(sampledAt.Value) >= TimeSpan.FromSeconds(30)))
                {
                    sampledAt = _timeProvider.GetTimestamp();
                    await RecordQueueAsync(metrics, stoppingToken);
                }

                for (int index = 0; index < _options.BatchSize; index++)
                {
                    stoppingToken.ThrowIfCancellationRequested();

                    // Каждая попытка получает собственные scoped-обработчики.
                    await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                    OutboxProcessor processor = CreateProcessor(scope.ServiceProvider);

                    if (!await processor.ProcessNextAsync(metrics, stoppingToken))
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

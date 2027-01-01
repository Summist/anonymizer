using Anonymizer.Infrastructure.Queues;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Фоновый процессор исходящей очереди одного модуля.
/// </summary>
/// <typeparam name="TStore">Конкретное хранилище модуля.</typeparam>
public sealed partial class OutboxWorker<TStore> : BackgroundService
    where TStore : class, IOutboxStore
{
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
    /// <param name="cancellationToken">Отмена чтения или истечение срока измерения.</param>
    /// <returns>Задача чтения и публикации показателей.</returns>
    private async Task RecordQueueAsync(
        QueueMetrics metrics,
        CancellationToken cancellationToken)
    {
        // Хранилище может не предоставлять отдельное чтение статистики.
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

        Func<CancellationToken, Task<(long Count, DateTimeOffset? Oldest)>>? read = scope.ServiceProvider
            .GetKeyedService<Func<CancellationToken, Task<(long Count, DateTimeOffset? Oldest)>>>(typeof(TStore));

        if (read is null)
        {
            return;
        }

        (long count, DateTimeOffset? oldest) = await read(cancellationToken);

        metrics.RecordQueue(
            count,
            oldest);
    }

    /// <summary>
    /// Запускает общий цикл опроса с метриками исходящей очереди модуля.
    /// </summary>
    /// <param name="stoppingToken">Сигнал остановки службы.</param>
    /// <returns>Задача фонового цикла.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Метрики принадлежат конкретному запуску, обработчики создаются на каждую попытку.
        using var metrics = new OutboxMetrics(
            typeof(TStore).Name,
            _logger,
            _timeProvider);

        await QueuePolling.RunAsync(
            scopeFactory: _scopeFactory,
            timeProvider: _timeProvider,
            batchSize: _options.BatchSize,
            interval: _options.PollingInterval,
            processNext: (
                services,
                token) => ProcessNextAsync(
                    services,
                    metrics,
                    token),
            reportFailure: LogCycleFailure,
            stoppingToken: stoppingToken,
            beforeBatch: token => MeasureQueueAsync(
                metrics.Queue,
                token));
    }

    /// <summary>
    /// Создаёт процессор из текущей области и выполняет одну попытку доставки.
    /// </summary>
    /// <param name="services">Сервисы отдельной попытки.</param>
    /// <param name="metrics">Метрики текущего воркера.</param>
    /// <param name="cancellationToken">Токен отмены обработки.</param>
    /// <returns>Признак обработки доступного сообщения.</returns>
    private Task<bool> ProcessNextAsync(
        IServiceProvider services,
        OutboxMetrics metrics,
        CancellationToken cancellationToken)
    {
        OutboxProcessor processor = CreateProcessor(services);

        return processor.ProcessNextAsync(
            metrics,
            cancellationToken);
    }

    /// <summary>
    /// Запускает измерение очереди перед очередной пачкой сообщений.
    /// </summary>
    /// <param name="metrics">Метрики текущей очереди.</param>
    /// <param name="cancellationToken">Сигнал остановки воркера.</param>
    /// <returns>Задача измерения очереди.</returns>
    private Task MeasureQueueAsync(
        QueueMetrics metrics,
        CancellationToken cancellationToken)
    {
        return metrics.MeasureAsync(
            token => RecordQueueAsync(
                metrics,
                token),
            LogMeasurementFailure,
            cancellationToken);
    }

    /// <summary>
    /// Записывает технический сбой цикла исходящей очереди без содержимого события.
    /// </summary>
    [LoggerMessage(
        EventId = 1,
        EventName = "OutboxCycleFailed",
        Level = LogLevel.Error,
        Message = "Сбой цикла Outbox: {ExceptionType}.")]
    private partial void LogCycleFailure(string exceptionType);

    /// <summary>
    /// Предупреждает о сбое измерения, не останавливая доставку.
    /// </summary>
    [LoggerMessage(
        EventId = 4,
        EventName = "OutboxMeasurementFailed",
        Level = LogLevel.Warning,
        Message = "Сбой чтения показателей исходящей очереди. Тип ошибки {ExceptionType}.")]
    private partial void LogMeasurementFailure(string exceptionType);
}

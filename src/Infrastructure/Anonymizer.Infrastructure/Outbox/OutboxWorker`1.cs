using Anonymizer.Infrastructure.Queues;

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
    /// <param name="cancellationToken">Отмена чтения или истечение срока измерения.</param>
    /// <returns>Задача чтения и публикации показателей.</returns>
    private async Task RecordQueueAsync(QueueMetrics metrics, CancellationToken cancellationToken)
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

        metrics.RecordQueue(count, oldest);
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
            _scopeFactory,
            _timeProvider,
            _options.BatchSize,
            _options.PollingInterval,
            (services, token) => CreateProcessor(services)
                .ProcessNextAsync(metrics, token),
            type => _logFailure(_logger, type, null),
            stoppingToken,
            beforeBatch: token => metrics.Queue.MeasureAsync(
                cancellation => RecordQueueAsync(metrics.Queue, cancellation),
                type => _logMeasurementFailure(_logger, type, null),
                token));
    }
}

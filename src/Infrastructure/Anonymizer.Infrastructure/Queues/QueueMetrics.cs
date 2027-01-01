using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Anonymizer.Infrastructure.Queues;

/// <summary>
/// Собирает показатели попыток и ограничивает частоту чтения очереди одним воркером.
/// </summary>
public sealed class QueueMetrics : IDisposable
{
    /// <summary>
    /// Источник времени для расчёта возраста и интервала чтения очереди.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Общие метки показателей конкретной очереди.
    /// </summary>
    private readonly TagList _tags;

    /// <summary>
    /// Счётчик зафиксированных попыток обработки.
    /// </summary>
    private readonly Counter<long> _attempts;

    /// <summary>
    /// Распределение длительности попыток в секундах.
    /// </summary>
    private readonly Histogram<double> _duration;

    /// <summary>
    /// Текущее число незавершённых сообщений.
    /// </summary>
    private readonly Gauge<long> _pending;

    /// <summary>
    /// Возраст старейшего незавершённого сообщения в секундах.
    /// </summary>
    private readonly Gauge<double> _oldestAge;

    /// <summary>
    /// Отметка монотонного времени последнего чтения снимка очереди.
    /// </summary>
    private long? _lastMeasurement;

    /// <summary>
    /// Создаёт инструменты на время работы одной фоновой службы.
    /// </summary>
    /// <param name="meterName">Имя источника измерений.</param>
    /// <param name="prefix">Общая часть имён показателей очереди.</param>
    /// <param name="timeProvider">Часы для расчёта возраста и интервала чтения.</param>
    /// <param name="store">Имя хранилища для очередей нескольких модулей.</param>
    public QueueMetrics(
        string meterName,
        string prefix,
        TimeProvider timeProvider,
        string? store = null)
    {
        // Метка хранилища нужна только при общем источнике для нескольких очередей.
        _timeProvider = timeProvider;

        if (store is not null)
        {
            _tags.Add(
                "store",
                store);
        }

        Meter = new Meter(meterName);

        _attempts = Meter.CreateCounter<long>(
            $"{prefix}.attempts",
            "{attempt}");
        _duration = Meter.CreateHistogram<double>(
            $"{prefix}.attempt.duration",
            "s");
        _pending = Meter.CreateGauge<long>(
            $"{prefix}.pending",
            "{message}");
        _oldestAge = Meter.CreateGauge<double>(
            $"{prefix}.oldest.age",
            "s");
    }

    /// <summary>
    /// Источник для дополнительных показателей конкретной очереди.
    /// </summary>
    public Meter Meter { get; }

    /// <summary>
    /// Учитывает одну попытку после фиксации результата.
    /// </summary>
    /// <param name="outcome">Стабильное имя исхода.</param>
    /// <param name="elapsed">Длительность попытки с сохранением результата.</param>
    public void RecordAttempt(
        string outcome,
        TimeSpan elapsed)
    {
        // Метка исхода относится только к попыткам.
        TagList tags = _tags;

        tags.Add(
            "outcome",
            outcome);

        _attempts.Add(
            1,
            in tags);

        _duration.Record(
            elapsed.TotalSeconds,
            in tags);
    }

    /// <summary>
    /// Записывает размер очереди и возраст самого старого сообщения.
    /// </summary>
    /// <param name="count">Число незавершённых сообщений.</param>
    /// <param name="oldest">Время создания старейшего сообщения или отсутствие записей.</param>
    public void RecordQueue(
        long count,
        DateTimeOffset? oldest)
    {
        // Пустой очереди и сообщениям из будущего соответствует нулевой возраст.
        DateTimeOffset now = _timeProvider.GetUtcNow();
        double age = oldest.HasValue ? (now - oldest.Value).TotalSeconds : 0;

        _pending.Record(
            count,
            in _tags);

        _oldestAge.Record(
            Math.Max(
                0,
                age),
            in _tags);
    }

    /// <summary>
    /// Перед пачкой читает снимок только при наличии подписчиков и не чаще раза в полминуты.
    /// </summary>
    /// <param name="recordQueue">Чтение и публикация снимка конкретной очереди.</param>
    /// <param name="reportFailure">Запись имени типа ошибки без её содержимого.</param>
    /// <param name="stoppingToken">Сигнал остановки службы.</param>
    /// <param name="additionalEnabled">Подписка на дополнительные показатели снимка.</param>
    /// <returns>Задача сбора показателей.</returns>
    public async Task MeasureAsync(
        Func<CancellationToken, Task> recordQueue,
        Action<string> reportFailure,
        CancellationToken stoppingToken,
        bool additionalEnabled = false)
    {
        // Подписка только на попытки не требует обращения к хранилищу.
        if (!_pending.Enabled && !_oldestAge.Enabled && !additionalEnabled)
        {
            return;
        }

        // Ограничиваем частоту и при недоступной базе.
        if (_lastMeasurement is long last && _timeProvider.GetElapsedTime(last) < TimeSpan.FromSeconds(30))
        {
            return;
        }

        _lastMeasurement = _timeProvider.GetTimestamp();

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(5),
            _timeProvider);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            timeout.Token,
            stoppingToken);

        try
        {
            await recordQueue(linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Сбой измерения не должен останавливать доставку.
            reportFailure(exception.GetType().Name);
        }
    }

    /// <summary>
    /// Завершает публикацию показателей очереди.
    /// </summary>
    public void Dispose()
    {
        // Вместе с источником освобождаются и дополнительные инструменты.
        Meter.Dispose();
    }
}

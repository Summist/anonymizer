using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Workers;

using Microsoft.Extensions.Logging;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет публикацию показателей и безопасную диагностику отказов.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Identity Outbox Worker")]
public sealed class EmailDeliveryMetricsTests
{
    /// <summary>
    /// Обе метрики попытки содержат только исход, а журнал позволяет найти письмо.
    /// </summary>
    /// <param name="status">Состояние после сохранения.</param>
    /// <param name="outcome">Ожидаемая метка.</param>
    /// <param name="level">Уровень записи в журнале.</param>
    [Theory]
    [InlineData(EmailMessageStatus.Pending, "retry", LogLevel.Warning)]
    [InlineData(EmailMessageStatus.Failed, "failed", LogLevel.Error)]
    public void RecordAttempt_Refusal_ReportsOnlyOutcome(
        EmailMessageStatus status,
        string outcome,
        LogLevel level)
    {
        // Подписываемся только на измерения почтовой очереди.
        using var logs = new RecordingLoggerProvider();
        using var metrics = new EmailDeliveryMetrics(
            TimeProvider.System,
            logs.CreateLogger("test"));
        var measurements = new ConcurrentQueue<EmailMeasurement>();
        using MeterListener listener = EmailMeasurement.Subscribe(measurements);

        // Идентификатор допустим только в журнале.
        var id = Guid.CreateVersion7();
        metrics.RecordAttempt(
            id,
            status,
            TimeSpan.FromMilliseconds(250));

        EmailMeasurement attempt = Assert.Single(measurements, item => item.Name == "notifications.email.attempts");
        EmailMeasurement duration = Assert.Single(measurements, item => item.Name == "notifications.email.attempt.duration");

        Assert.Equal(1, attempt.Value);
        Assert.Equal(0.25, duration.Value);

        var expected = new KeyValuePair<string, object?>(
            "outcome",
            outcome);

        Assert.Equal(expected, Assert.Single(attempt.Tags));
        Assert.Equal(expected, Assert.Single(duration.Tags));

        RecordingLoggerProvider.RecordedLogEntry entry = Assert.Single(logs.Entries);

        Assert.Equal(level, entry.Level);
        Assert.Contains(
            id.ToString(),
            entry.Message,
            StringComparison.Ordinal);
        Assert.Null(entry.ExceptionText);
    }

    /// <summary>
    /// Снимок нужен только при подписке, а сбой чтения ограничен тем же интервалом.
    /// </summary>
    /// <returns>Задача проверки частоты и восстановления после сбоя.</returns>
    [Fact]
    public async Task MeasureAsync_ReadySubscriber_ThrottlesReadsAndRecoversAfterFailure()
    {
        // Без слушателя запрос в базу не выполняется.
        var timeProvider = new TestClock();
        using var logs = new RecordingLoggerProvider();
        using var metrics = new EmailDeliveryMetrics(
            timeProvider,
            logs.CreateLogger("test"));
        int reads = 0;
        Func<CancellationToken, Task<EmailQueueSnapshot>> read = token =>
        {
            Assert.True(token.CanBeCanceled);

            reads++;

            if (reads == 1)
            {
                throw new InvalidOperationException("Скрытые данные");
            }

            return Task.FromResult(new EmailQueueSnapshot(
                7,
                3,
                1,
                DateTimeOffset.UnixEpoch));
        };

        await metrics.MeasureAsync(
            read,
            CancellationToken.None);

        Assert.Equal(0, reads);

        // Достаточно подписки на один дополнительный показатель.
        var ready = new ConcurrentQueue<EmailMeasurement>();
        using MeterListener listener = EmailMeasurement.Subscribe(
            ready,
            "notifications.email.ready");

        await metrics.MeasureAsync(
            read,
            CancellationToken.None);
        RecordingLoggerProvider.RecordedLogEntry entry = Assert.Single(logs.Entries);

        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.ExceptionText);
        Assert.DoesNotContain(
            "Скрытые данные",
            entry.Message,
            StringComparison.Ordinal);

        // Пустой снимок при сбое исказил бы состояние очереди.
        timeProvider.Seconds = 29;
        await metrics.MeasureAsync(
            read,
            CancellationToken.None);

        Assert.Equal(1, reads);
        Assert.Empty(ready);

        timeProvider.Seconds = 30;
        await metrics.MeasureAsync(
            read,
            CancellationToken.None);

        Assert.Equal(2, reads);
        Assert.Equal(3, Assert.Single(ready).Value);
    }

    /// <summary>
    /// Возраст отсчитывается от создания старейшего письма и обнуляется при опустошении очереди.
    /// </summary>
    /// <returns>Задача проверки двух последовательных снимков.</returns>
    [Fact]
    public async Task MeasureAsync_QueueDrained_ResetsAllGauges()
    {
        // У каждого показателя своё значение, чтобы обнаружить перепутанные поля.
        var timeProvider = new TestClock { Seconds = 90 };
        using var logs = new RecordingLoggerProvider();
        using var metrics = new EmailDeliveryMetrics(
            timeProvider,
            logs.CreateLogger("test"));
        var measurements = new ConcurrentQueue<EmailMeasurement>();
        using MeterListener listener = EmailMeasurement.Subscribe(measurements);

        var snapshot = new EmailQueueSnapshot(
            7,
            3,
            1,
            DateTimeOffset.UnixEpoch);
        await metrics.MeasureAsync(
            _ => Task.FromResult(snapshot),
            CancellationToken.None);

        Assert.Equal(7, Assert.Single(measurements, item => item.Name == "notifications.email.pending").Value);
        Assert.Equal(3, Assert.Single(measurements, item => item.Name == "notifications.email.ready").Value);
        Assert.Equal(1, Assert.Single(measurements, item => item.Name == "notifications.email.leased").Value);
        Assert.Equal(90, Assert.Single(measurements, item => item.Name == "notifications.email.oldest.age").Value);
        Assert.All(measurements, item => Assert.Empty(item.Tags));

        // После обработки последнего письма не должно остаться старых значений.
        timeProvider.Seconds += 30;
        measurements.Clear();
        var empty = new EmailQueueSnapshot(
            0,
            0,
            0,
            null);
        await metrics.MeasureAsync(
            _ => Task.FromResult(empty),
            CancellationToken.None);

        Assert.Equal(4, measurements.Count);
        Assert.All(measurements, item => Assert.Equal(0, item.Value));
    }

    /// <summary>
    /// Управляет интервалами опроса без реального ожидания.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        internal long Seconds { get; set; }

        /// <summary>
        /// Возвращает время, прошедшее с начала эпохи.
        /// </summary>
        /// <returns>Момент измерения возраста письма.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            // Оба источника времени продвигаются синхронно.
            return DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
        }

        /// <summary>
        /// Возвращает число тактов с начала проверки.
        /// </summary>
        /// <returns>Метка монотонных часов.</returns>
        public override long GetTimestamp()
        {
            // Используем ту же частоту, что и при вычислении интервала.
            return Seconds * TimestampFrequency;
        }
    }
}

/// <summary>
/// Хранит показания почтового воркера вместе с копией меток.
/// </summary>
/// <param name="Name">Имя показателя.</param>
/// <param name="Value">Измеренное значение.</param>
/// <param name="Tags">Метки конкретного измерения.</param>
internal sealed record EmailMeasurement(
    string Name,
    double Value,
    KeyValuePair<string, object?>[] Tags)
{
    /// <summary>
    /// Подписывается на показатели писем до запуска фоновой службы.
    /// </summary>
    /// <param name="measurements">Приёмник измерений из потока воркера.</param>
    /// <param name="name">Один показатель или все при отсутствии ограничения.</param>
    /// <returns>Подписка на время проверки.</returns>
    internal static MeterListener Subscribe(
        ConcurrentQueue<EmailMeasurement> measurements,
        string? name = null)
    {
        // Исключаем инструменты других очередей, работающих в том же процессе.
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == "Anonymizer.Notifications" && (name is null || instrument.Name == name))
            {
                source.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new EmailMeasurement(
                instrument.Name,
                value,
                tags.ToArray())));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new EmailMeasurement(
                instrument.Name,
                value,
                tags.ToArray())));
        listener.Start();

        return listener;
    }
}

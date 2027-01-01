using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Infrastructure.Queues;

/// <summary>
/// Выполняет ограниченные пачки работы с отдельной областью зависимостей на попытку.
/// </summary>
public static class QueuePolling
{
    /// <summary>
    /// Опрашивает очередь до остановки, делая паузу после пачки или сбоя.
    /// </summary>
    /// <param name="scopeFactory">Фабрика областей обработки.</param>
    /// <param name="timeProvider">Часы для пауз между пачками.</param>
    /// <param name="batchSize">Лимит попыток за цикл.</param>
    /// <param name="interval">Пауза между циклами.</param>
    /// <param name="processNext">Обработка одной записи с признаком наличия работы.</param>
    /// <param name="reportFailure">Регистрация типа исключения без текста и данных записи.</param>
    /// <param name="stoppingToken">Сигнал остановки.</param>
    /// <param name="beforeBatch">Необязательное действие перед очередной пачкой.</param>
    /// <returns>Задача фонового опроса.</returns>
    /// <exception cref="ArgumentNullException">Не передана обязательная зависимость.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Недопустимый размер пачки или интервал.</exception>
    public static async Task RunAsync(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        int batchSize,
        TimeSpan interval,
        Func<IServiceProvider, CancellationToken, Task<bool>> processNext,
        Action<string> reportFailure,
        CancellationToken stoppingToken,
        Func<CancellationToken, Task>? beforeBatch = null)
    {
        // Некорректные настройки не должны приводить к непрерывному опросу.
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(processNext);
        ArgumentNullException.ThrowIfNull(reportFailure);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(
            interval,
            TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            interval,
            TimeSpan.FromMilliseconds(uint.MaxValue - 1));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (beforeBatch is not null)
                {
                    await beforeBatch(stoppingToken).ConfigureAwait(false);
                }

                // После первой пустой выборки остальные попытки пачки не нужны.
                for (int index = 0; index < batchSize; index++)
                {
                    stoppingToken.ThrowIfCancellationRequested();

                    await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();

                    if (!await processNext(
                        scope.ServiceProvider,
                        stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                // Детали исключения могут содержать адрес, ответ сервера или данные события.
                reportFailure(error.GetType().Name);
            }

            try
            {
                await Task.Delay(
                    interval,
                    timeProvider,
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}

using System.Diagnostics;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Сериализует сохранение прогресса и продление аренды одного задания.
/// </summary>
public sealed class WorkflowProgress : IDisposable
{
    /// <summary>
    /// Хранилище приватных заданий и их версий.
    /// </summary>
    private readonly IWorkflowJobStore _store;

    /// <summary>
    /// Публикация метаданных владельцу задания.
    /// </summary>
    private readonly IWorkflowProgressPublisher _publisher;

    /// <summary>
    /// Локальная сериализация изменений прогресса и аренды.
    /// </summary>
    private readonly SemaphoreSlim _updateLock = new(1, 1);

    /// <summary>
    /// Последние реальные счётчики текущей фазы и монотонная отметка отправки.
    /// </summary>
    private WorkflowProgressMetrics? _metrics;

    /// <summary>
    /// Монотонная отметка времени последней отправки метрик.
    /// </summary>
    private long _lastTelemetryTimestamp;

    /// <summary>
    /// Текущий сохранённый снимок задания с актуальной версией.
    /// </summary>
    public WorkflowJob Job { get; private set; }

    /// <summary>
    /// Создаёт координатор прогресса и сохранения аренды одного задания.
    /// </summary>
    /// <param name="store">Хранилище снимков задания.</param>
    /// <param name="publisher">Канал публикации прогресса.</param>
    /// <param name="job">Начальный снимок задания.</param>
    public WorkflowProgress(
        IWorkflowJobStore store,
        IWorkflowProgressPublisher publisher,
        WorkflowJob job)
    {
        _store = store;
        _publisher = publisher;
        Job = job;
    }

    /// <summary>
    /// Сохраняет изменение процентов, не создавая запись на каждое совпадение.
    /// </summary>
    /// <param name="progress">Новый процент выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>true при сохранении или отсутствии необходимости обновления; иначе false.</returns>
    public async Task<bool> ReportAsync(
        int progress,
        CancellationToken cancellationToken)
    {
        await _updateLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (progress <= Job.Progress)
            {
                return true;
            }

            return await SaveCoreAsync(
                Job.Stage,
                progress,
                Job.Payload,
                null,
                cancellationToken).ConfigureAwait(false) is null;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    /// <summary>
    /// Отправляет измеренные счётчики не чаще двух секунд, а смену фазы сразу.
    /// </summary>
    /// <param name="progress">Новый процент выполнения.</param>
    /// <param name="phase">Текущая измеряемая фаза обработки.</param>
    /// <param name="processed">Число обработанных единиц.</param>
    /// <param name="total">Общий объём единиц либо null, если неизвестен.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>true при успешном обновлении или ограничении частоты; иначе false.</returns>
    public async Task<bool> ReportDetailedAsync(
        int progress,
        string phase,
        long processed,
        long? total,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (phase is not ("malware" or "count" or "scan" or "prepare" or "write" or "verify" or "restore") ||
            processed < 0 || total < 0 || total is long known && processed > known)
        {
            throw new ArgumentOutOfRangeException(nameof(processed));
        }

        long now = Stopwatch.GetTimestamp();

        bool force = ShouldPublishImmediately(progress, phase, processed, total);

        if (!force && Stopwatch.GetElapsedTime(_lastTelemetryTimestamp, now) < TimeSpan.FromSeconds(2))
        {
            return true;
        }

        await _updateLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            force = ShouldPublishImmediately(progress, phase, processed, total);

            if (!force && Stopwatch.GetElapsedTime(_lastTelemetryTimestamp, now) < TimeSpan.FromSeconds(2))
            {
                return true;
            }

            _metrics = new WorkflowProgressMetrics(
                phase,
                processed,
                total);

            _lastTelemetryTimestamp = now;

            return await SaveCoreAsync(
                Job.Stage,
                Math.Max(progress, Job.Progress),
                Job.Payload,
                null,
                cancellationToken).ConfigureAwait(false) is null;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    /// <summary>
    /// Не задерживает смену фазы, появление общего объёма или завершение измеренной работы.
    /// </summary>
    /// <param name="progress">Новый процент выполнения.</param>
    /// <param name="phase">Текущая измеряемая фаза обработки.</param>
    /// <param name="processed">Число обработанных единиц.</param>
    /// <param name="total">Общий объём единиц либо null, если неизвестен.</param>
    /// <returns>Признак необходимости немедленной публикации.</returns>
    private bool ShouldPublishImmediately(int progress, string phase, long processed, long? total)
    {
        WorkflowProgressMetrics? metrics = _metrics;

        return metrics?.Phase != phase ||
               total is long known && (metrics.Total != known || processed == known && (metrics.Processed < known || progress > Job.Progress));
    }

    /// <summary>
    /// Продлевает аренду независимо от процентов во время длительной операции.
    /// </summary>
    /// <param name="processingCancellation">Источник отмены основной операции при потере аренды.</param>
    /// <param name="heartbeatCancellation">Токен завершения фонового продления.</param>
    /// <param name="interval">Интервал продления либо null для стандартных тридцати секунд.</param>
    /// <returns>Задача фонового продления аренды.</returns>
    /// <remarks>
    /// При отказе хранилища отменяет основную операцию.
    /// </remarks>
    public async Task KeepAliveAsync(
        CancellationTokenSource processingCancellation,
        CancellationToken heartbeatCancellation,
        TimeSpan? interval = null)
    {
        using var timer = new PeriodicTimer(interval ?? TimeSpan.FromSeconds(30));

        try
        {
            while (await timer.WaitForNextTickAsync(heartbeatCancellation).ConfigureAwait(false))
            {
                await _updateLock.WaitAsync(heartbeatCancellation).ConfigureAwait(false);

                try
                {
                    OperationError? error = await SaveCoreAsync(
                        Job.Stage,
                        Job.Progress,
                        Job.Payload,
                        null,
                        heartbeatCancellation).ConfigureAwait(false);

                    if (error is not null)
                    {
                        await processingCancellation.CancelAsync().ConfigureAwait(false);

                        return;
                    }
                }
                finally
                {
                    _updateLock.Release();
                }
            }
        }
        catch (OperationCanceledException) when (heartbeatCancellation.IsCancellationRequested)
        {
            // Основная операция завершена или хост останавливается.
        }
        catch (Exception)
        {
            // При потере связи с хранилищем нельзя продолжать с неподтверждённой арендой.
            await processingCancellation.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Сохраняет итог этапа с проверкой версии аренды.
    /// </summary>
    /// <param name="stage">Следующий этап задания.</param>
    /// <param name="progress">Новый процент выполнения.</param>
    /// <param name="payload">Сериализованный снимок задания.</param>
    /// <param name="errorCode">Безопасный код ошибки либо null.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка сохранения либо null при успехе.</returns>
    public async Task<OperationError?> SaveAsync(
        WorkflowStage stage,
        int progress,
        byte[] payload,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        await _updateLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await SaveCoreAsync(
                stage,
                progress,
                payload,
                errorCode,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    /// <summary>
    /// Публикует только ранее сохранённое состояние.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача публикации сохранённого состояния.</returns>
    /// <remarks>
    /// Отказ доставки уведомления не отменяет сохранённое состояние.
    /// </remarks>
    public async Task PublishAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _publisher.PublishAsync(
                Job.OwnerId,
                WorkflowPayload.Summarize(Job) with { Metrics = _metrics },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Состояние доступно через HTTP, даже если оповещение не доставлено.
        }
    }

    /// <summary>
    /// Обновляет актуальный снимок по версии рабочей аренды.
    /// </summary>
    /// <param name="stage">Следующий этап задания.</param>
    /// <param name="progress">Новый процент выполнения.</param>
    /// <param name="payload">Сериализованный снимок задания.</param>
    /// <param name="errorCode">Безопасный код ошибки либо null.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка сохранения либо null при успехе.</returns>
    /// <remarks>
    /// Вызывается под локальной блокировкой обновления.
    /// </remarks>
    private async Task<OperationError?> SaveCoreAsync(
        WorkflowStage stage,
        int progress,
        byte[] payload,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        Result<WorkflowJob, OperationError> result = await _store.TryUpdateAsync(
            Job,
            stage,
            progress,
            payload,
            errorCode,
            cancellationToken).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return error;
        }

        if (Job.Stage != stage)
        {
            _metrics = null;
            _lastTelemetryTimestamp = 0;
        }

        Job = (WorkflowJob)result.Value;

        await PublishAsync(cancellationToken).ConfigureAwait(false);

        return null;
    }

    /// <summary>
    /// Освобождает локальную блокировку после остановки фонового продления аренды.
    /// </summary>
    public void Dispose()
    {
        _updateLock.Dispose();
    }
}

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Анализирует приватный артефакт потоково и подготавливает завершённое рабочее поколение.
/// </summary>
/// <remarks>
/// Исходный файл проверяется антивирусом целиком до анализа. Результат становится видимым только при отдельном успешном переводе задания в этап Review по текущей аренде.
/// </remarks>
public sealed class LargeWorkflowScanner
{
    /// <summary>
    /// Хранилище приватных артефактов, из которого открывается исходный документ.
    /// </summary>
    private readonly IWorkflowArtifactStore _artifacts;

    /// <summary>
    /// Потоковый адаптер поддерживаемых форматов для чтения текстовых сегментов.
    /// </summary>
    private readonly IStreamingDocumentAdapter _documentAdapter;

    /// <summary>
    /// Хранилище рабочих порций сегментов и кандидатов текущей аренды.
    /// </summary>
    private readonly IWorkflowBatchStore _batches;

    /// <summary>
    /// Антивирусный порт проверки содержимого исходного файла.
    /// </summary>
    private readonly IWorkflowMalwareScanner _malwareScanner;

    /// <summary>
    /// Обработчик прикладного запроса детектирования чувствительных данных.
    /// </summary>
    private readonly ScanTextQueryHandler _scanHandler;

    /// <summary>
    /// Создаёт исполнитель анализа с прикладными портами хранения и проверки.
    /// </summary>
    /// <param name="artifacts">Хранилище исходных артефактов.</param>
    /// <param name="documentAdapter">Потоковый адаптер документов.</param>
    /// <param name="batches">Хранилище рабочих порций.</param>
    /// <param name="malwareScanner">Порт антивирусной проверки.</param>
    /// <param name="scanHandler">Обработчик запроса анализа текста.</param>
    /// <exception cref="ArgumentNullException">Не задана одна из обязательных зависимостей.</exception>
    public LargeWorkflowScanner(
        IWorkflowArtifactStore artifacts,
        IStreamingDocumentAdapter documentAdapter,
        IWorkflowBatchStore batches,
        IWorkflowMalwareScanner malwareScanner,
        ScanTextQueryHandler scanHandler)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(documentAdapter);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(malwareScanner);
        ArgumentNullException.ThrowIfNull(scanHandler);

        _artifacts = artifacts;
        _documentAdapter = documentAdapter;
        _batches = batches;
        _malwareScanner = malwareScanner;
        _scanHandler = scanHandler;
    }

    /// <summary>
    /// Проверяет весь исходный файл антивирусом, затем сохраняет сегменты и находки по аренде.
    /// </summary>
    /// <param name="manifest">Манифест большого задания.</param>
    /// <param name="progress">Координатор прогресса текущего арендованного задания.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Подготовленный переход в Review с сериализованным манифестом либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Для XLSX предварительно измеряется количество фактических текстовых сегментов. При потере аренды или несоответствии итоговых счётчиков рабочее поколение не публикуется.
    /// </remarks>
    public async Task<Result<LargeWorkflowOutcome, OperationError>> ScanAsync(
        LargeWorkflowManifest manifest,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(progress);

        cancellationToken.ThrowIfCancellationRequested();

        WorkflowJob job = progress.Job;

        if (job.LeaseId is not Guid leaseId)
        {
            return LostLease();
        }

        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            job.OwnerId,
            manifest.SourceId,
            cancellationToken).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var source = (Stream)opened.Value;

        if (!source.CanSeek || !source.CanRead)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        source.Position = 0;

        // Сканер подтверждает результат только после проверки всего файла.
        // Переданные ему байты не означают, что проверена соответствующая часть документа.
        if (!await progress.ReportDetailedAsync(
                0,
                "malware",
                0,
                null,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<bool, OperationError> scanResult = await _malwareScanner.ScanAsync(
            source,
            cancellationToken).ConfigureAwait(false);

        if (scanResult.Value is OperationError malwareError)
        {
            return malwareError;
        }

        if (scanResult.Value is not true || source.Position != source.Length)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        source.Position = 0;

        DocumentReadSummary? counted = null;

        if (manifest.Extension == ".xlsx")
        {
            // Размер сжатого ZIP не отражает количество ячеек. Считаем только фрагменты,
            // которые адаптер действительно передаст анализу, не сохраняя исходные строки.
            Result<DocumentReadSummary, OperationError> countedResult = await CountSegmentsAsync(
                source,
                manifest.Extension,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (countedResult.Value is OperationError countError)
            {
                return countError;
            }

            counted = (DocumentReadSummary)countedResult.Value;
            source.Position = 0;
        }

        if (!await progress.ReportDetailedAsync(
                10,
                "scan",
                0,
                counted?.SegmentCount,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        using var accumulator = new LargeWorkflowScanAccumulator(
            _batches,
            job,
            leaseId,
            _scanHandler);

        OperationError? readError = await ReadAndAnalyzeAsync(
            source,
            manifest.Extension,
            counted,
            accumulator,
            progress,
            cancellationToken).ConfigureAwait(false);

        if (readError is not null)
        {
            return readError;
        }

        OperationError? flushError = await accumulator.FlushAsync(cancellationToken).ConfigureAwait(false);

        if (flushError is not null)
        {
            return flushError;
        }

        if (!await progress.ReportDetailedAsync(
                90,
                "scan",
                accumulator.SegmentCount,
                accumulator.SegmentCount,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Рабочие пакеты становятся видимыми только при атомарном переходе задания в Review.
        // Устаревший рабочий процесс не может опубликовать результат другой аренды.
        accumulator.CompleteManifest(
            manifest,
            leaseId);

        return new LargeWorkflowOutcome(
            WorkflowStage.Review,
            manifest.Serialize());
    }

    /// <summary>
    /// Измеряет полный объём работы XLSX без запуска детекторов и сохранения фрагментов.
    /// </summary>
    /// <param name="source">Открытый исходный поток в начальной позиции.</param>
    /// <param name="extension">Расширение исходного файла.</param>
    /// <param name="progress">Координатор прогресса и проверки рабочей аренды.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Проверенные счётчики сегментов и единиц UTF-16 либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Разбор сверяет непрерывность индексов и итоговые счётчики адаптера. При отказе обратного вызова отмена прекращает чтение и преобразуется в этот отказ; внешняя отмена распространяется.
    /// </remarks>
    private async Task<Result<DocumentReadSummary, OperationError>> CountSegmentsAsync(
        Stream source,
        string extension,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        if (!await progress.ReportDetailedAsync(
                10,
                "count",
                0,
                null,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        using var countingCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        OperationError? callbackError = null;
        long segmentCount = 0;
        long textLength = 0;

        // Обратный вызов проверяет непрерывность сегментов, обновляет счётчики и останавливает чтение при потере аренды.
        async ValueTask CountSegmentAsync(
            DocumentTextSegment segment,
            CancellationToken segmentCancellationToken)
        {
            segmentCancellationToken.ThrowIfCancellationRequested();

            if (segment.Index != segmentCount)
            {
                callbackError = WorkflowErrors.Input("anonymization.invalid_document");
            }
            else
            {
                segmentCount++;
                textLength += segment.Text.Length;

                if (!await progress.ReportDetailedAsync(
                        10,
                        "count",
                        segmentCount,
                        null,
                        segmentCancellationToken).ConfigureAwait(false))
                {
                    callbackError = LostLease();
                }
            }

            if (callbackError is not null)
            {
                await countingCancellation.CancelAsync().ConfigureAwait(false);
            }
        }

        Result<DocumentReadSummary, OperationError> result;

        try
        {
            result = await _documentAdapter.ReadAsync(
                source,
                extension,
                CountSegmentAsync,
                countingCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callbackError is not null && !cancellationToken.IsCancellationRequested)
        {
            return callbackError;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (callbackError is not null)
        {
            return callbackError;
        }

        if (result.Value is OperationError readError)
        {
            return readError;
        }

        var summary = (DocumentReadSummary)result.Value;

        if (summary.SegmentCount != segmentCount || summary.TextLength != textLength)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        return summary;
    }

    /// <summary>
    /// Передаёт сегменты в ограниченный приёмник и прекращает чтение при его безопасном отказе.
    /// </summary>
    /// <param name="source">Открытый исходный поток в начальной позиции.</param>
    /// <param name="extension">Расширение исходного файла.</param>
    /// <param name="counted">Результат предварительного подсчёта сегментов XLSX либо null.</param>
    /// <param name="accumulator">Приёмник сегментов и их кандидатов.</param>
    /// <param name="progress">Координатор прогресса и проверки рабочей аренды.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Null при успешном чтении и анализе всех сегментов либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Для XLSX используется измеренный объём работы, для текстовых форматов процент оценивается по прочитанным байтам. Итоги адаптера, приёмника и предварительного подсчёта должны совпадать.
    /// </remarks>
    private async Task<OperationError?> ReadAndAnalyzeAsync(
        Stream source,
        string extension,
        DocumentReadSummary? counted,
        LargeWorkflowScanAccumulator accumulator,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        using var analysisCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        OperationError? callbackError = null;

        // У текстовых форматов смещение приближает использованные байты.
        // Для XLSX используем результаты полного предварительного подсчёта, а не позицию ZIP.
        bool canEstimateProgress = extension is ".txt" or ".md" or ".csv";
        long sourceLength = source.Length;

        // Обратный вызов сохраняет очередной сегмент, сообщает прогресс и отменяет чтение при отказе.
        async ValueTask ReceiveSegmentAsync(
            DocumentTextSegment segment,
            CancellationToken segmentCancellationToken)
        {
            segmentCancellationToken.ThrowIfCancellationRequested();

            if (counted is not null && accumulator.SegmentCount >= counted.SegmentCount)
            {
                callbackError = WorkflowErrors.Input("anonymization.invalid_document");
            }
            else
            {
                callbackError = await accumulator.AppendSegmentAsync(
                    segment,
                    segmentCancellationToken).ConfigureAwait(false);
            }

            if (callbackError is null)
            {
                int percentage = 10;

                if (counted is not null && counted.SegmentCount > 0)
                {
                    percentage += (int)(accumulator.SegmentCount * 80 / counted.SegmentCount);
                }
                else if (canEstimateProgress && sourceLength > 0)
                {
                    long consumed = Math.Clamp(
                        source.Position,
                        0,
                        sourceLength);

                    percentage += (int)(consumed * 75 / sourceLength);
                }

                // Точный общий объём XLSX уже измерен; для текстовых форматов
                // его не подменяем оценкой из размера файла.
                if (!await progress.ReportDetailedAsync(
                        percentage,
                        "scan",
                        accumulator.SegmentCount,
                        counted?.SegmentCount,
                        segmentCancellationToken).ConfigureAwait(false))
                {
                    callbackError = LostLease();
                }
            }

            if (callbackError is not null)
            {
                await analysisCancellation.CancelAsync().ConfigureAwait(false);
            }
        }

        Result<DocumentReadSummary, OperationError> readResult;

        try
        {
            readResult = await _documentAdapter.ReadAsync(
                source,
                extension,
                ReceiveSegmentAsync,
                analysisCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callbackError is not null && !cancellationToken.IsCancellationRequested)
        {
            return callbackError;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (callbackError is not null)
        {
            return callbackError;
        }

        if (readResult.Value is OperationError readError)
        {
            return readError;
        }

        var summary = (DocumentReadSummary)readResult.Value;

        if (summary.SegmentCount != accumulator.SegmentCount ||
            summary.TextLength != accumulator.TextLength ||
            counted is not null && summary != counted)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        return null;
    }

    /// <summary>
    /// Формирует безопасный отказ при потере рабочей аренды или конкурентном переходе этапа.
    /// </summary>
    /// <returns>Ошибка конфликта версии задания.</returns>
    private static OperationError LostLease()
    {
        return WorkflowErrors.Conflict("anonymization.version_conflict");
    }
}

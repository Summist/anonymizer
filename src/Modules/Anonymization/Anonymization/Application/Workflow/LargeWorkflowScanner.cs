using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Анализирует приватный артефакт потоково и публикует только завершённое рабочее поколение.
/// </summary>
internal sealed class LargeWorkflowScanner
{
    private readonly IWorkflowArtifactStore _artifacts;
    private readonly IStreamingDocumentAdapter _documentAdapter;
    private readonly IWorkflowBatchStore _batches;
    private readonly IWorkflowMalwareScanner _malwareScanner;
    private readonly ScanTextQueryHandler _scanHandler;

    /// <summary>
    /// Создаёт исполнитель анализа с прикладными портами хранения и проверки.
    /// </summary>
    internal LargeWorkflowScanner(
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
    internal async Task<Result<LargeWorkflowOutcome, OperationError>> ScanAsync(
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

        if (!await progress.ReportAsync(
                10,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        source.Position = 0;

        using var accumulator = new LargeWorkflowScanAccumulator(
            _batches,
            job,
            leaseId,
            _scanHandler);

        OperationError? readError = await ReadAndAnalyzeAsync(
            source,
            manifest.Extension,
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

        if (!await progress.ReportAsync(
                90,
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
    /// Передаёт сегменты в ограниченный приёмник и прекращает чтение при его безопасном отказе.
    /// </summary>
    private async Task<OperationError?> ReadAndAnalyzeAsync(
        Stream source,
        string extension,
        LargeWorkflowScanAccumulator accumulator,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        using var analysisCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        OperationError? callbackError = null;

        // У текстовых форматов смещение приближает использованные байты; ZIP может
        // перематываться между частями. Для Office сохраняем фазу и её heartbeat,
        // не выдавая позицию произвольного ZIP-чтения за процент обработки.
        bool canEstimateProgress = extension is ".txt" or ".md" or ".csv";
        long sourceLength = source.Length;
        int lastReportedProgress = progress.Job.Progress;

        async ValueTask ReceiveSegmentAsync(
            DocumentTextSegment segment,
            CancellationToken segmentCancellationToken)
        {
            segmentCancellationToken.ThrowIfCancellationRequested();

            callbackError = await accumulator.AppendSegmentAsync(
                segment,
                segmentCancellationToken).ConfigureAwait(false);

            if (callbackError is null && canEstimateProgress && sourceLength > 0)
            {
                long consumed = Math.Clamp(
                    source.Position,
                    0,
                    sourceLength);

                int percentage = 10 + (int)(consumed * 75 / sourceLength);

                if (percentage >= lastReportedProgress + 5)
                {
                    if (await progress.ReportAsync(
                            percentage,
                            segmentCancellationToken).ConfigureAwait(false))
                    {
                        lastReportedProgress = percentage;
                    }
                    else
                    {
                        callbackError = LostLease();
                    }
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
            summary.TextLength != accumulator.TextLength)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        return null;
    }

    /// <summary>
    /// Формирует безопасный отказ при потере рабочей аренды или конкурентном переходе этапа.
    /// </summary>
    private static OperationError LostLease()
    {
        return WorkflowErrors.Conflict("anonymization.version_conflict");
    }
}

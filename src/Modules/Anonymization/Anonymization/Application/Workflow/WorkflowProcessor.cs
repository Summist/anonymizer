using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Выполняет арендованное задание: проверка, анализ, экспорт или восстановление.
/// </summary>
internal sealed class WorkflowProcessor
{
    /// <summary>
    /// Хранилище приватных заданий и их версий.
    /// </summary>
    private readonly IWorkflowJobStore _store;

    /// <summary>
    /// Канал публикации сохранённого состояния.
    /// </summary>
    private readonly IWorkflowProgressPublisher _progressPublisher;

    /// <summary>
    /// Извлечение и запись поддерживаемого формата документа.
    /// </summary>
    private readonly IDocumentAdapter _documentAdapter;

    /// <summary>
    /// Обязательная антивирусная проверка исходных и выходных файлов.
    /// </summary>
    private readonly IWorkflowMalwareScanner _malwareScanner;

    /// <summary>
    /// Обратимые замены и проверка подлинности каталога.
    /// </summary>
    private readonly MarkerEngine _markerEngine;

    /// <summary>
    /// Штатный прикладной обработчик поиска кандидатов.
    /// </summary>
    private readonly ScanTextQueryHandler _scanHandler;

    private readonly LargeWorkflowScanner? _largeScanner;
    private readonly LargeWorkflowWriter? _largeWriter;
    private readonly IWorkflowArtifactStore? _artifactStore;

    /// <summary>
    /// Создаёт исполнитель для анализа, экспорта и восстановления файла.
    /// </summary>
    public WorkflowProcessor(
        IWorkflowJobStore store,
        IWorkflowProgressPublisher progressPublisher,
        IDocumentAdapter documentAdapter,
        IWorkflowMalwareScanner malwareScanner,
        MarkerEngine markerEngine,
        IEnumerable<IEntityDetector> detectors,
        LargeWorkflowScanner? largeScanner = null,
        LargeWorkflowWriter? largeWriter = null,
        IWorkflowArtifactStore? artifactStore = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(progressPublisher);
        ArgumentNullException.ThrowIfNull(documentAdapter);
        ArgumentNullException.ThrowIfNull(malwareScanner);
        ArgumentNullException.ThrowIfNull(markerEngine);
        ArgumentNullException.ThrowIfNull(detectors);

        _store = store;
        _progressPublisher = progressPublisher;
        _documentAdapter = documentAdapter;
        _malwareScanner = malwareScanner;
        _markerEngine = markerEngine;
        _scanHandler = new ScanTextQueryHandler(detectors);
        _largeScanner = largeScanner;
        _largeWriter = largeWriter;
        _artifactStore = artifactStore;
    }

    /// <summary>
    /// Обрабатывает не более одного задания и не записывает результат устаревшей аренды.
    /// </summary>
    internal async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        WorkflowJob? job = await _store.ClaimAsync(cancellationToken).ConfigureAwait(false);

        if (job is null)
        {
            return false;
        }

        using var progress = new WorkflowProgress(
            _store,
            _progressPublisher,
            job);

        await progress.PublishAsync(cancellationToken).ConfigureAwait(false);

        using var processingCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        Task heartbeat = progress.KeepAliveAsync(
            processingCancellation,
            heartbeatCancellation.Token);

        Result<WorkflowOutcome, OperationError> result;

        try
        {
            if (LargeWorkflowManifest.IsLarge(job.Payload))
            {
                result = await ProcessLargeAsync(
                    job,
                    progress,
                    processingCancellation.Token).ConfigureAwait(false);
            }
            else
            {
                var payload = WorkflowPayload.Read(job.Payload);

                result = job.Stage switch
                {
                    WorkflowStage.Scanning => await ScanAsync(payload, progress, processingCancellation.Token).ConfigureAwait(false),
                    WorkflowStage.Exporting => await ExportAsync(payload, progress, processingCancellation.Token).ConfigureAwait(false),
                    WorkflowStage.Restoring => await RestoreAsync(payload, progress, processingCancellation.Token).ConfigureAwait(false),
                    _ => WorkflowErrors.Conflict("anonymization.invalid_stage")
                };
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result = LostLease();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Ошибки файловых форматов, детекторов и криптографии не содержат
            // исходных значений в состоянии задания.
            result = WorkflowErrors.Input("anonymization.processing_failed");
        }
        finally
        {
            await heartbeatCancellation.CancelAsync().ConfigureAwait(false);
            await heartbeat.ConfigureAwait(false);
        }

        if (processingCancellation.IsCancellationRequested)
        {
            if (result.Value is WorkflowOutcome cancelledOutcome)
            {
                await CleanupUnpublishedArtifactAsync(job, cancelledOutcome).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            return true;
        }

        if (result.Value is WorkflowOutcome outcome)
        {
            OperationError? completionError = await progress.SaveAsync(
                outcome.Stage,
                100,
                outcome.Payload,
                outcome.ErrorCode,
                cancellationToken).ConfigureAwait(false);

            if (completionError is not null)
            {
                await CleanupUnpublishedArtifactAsync(job, outcome).ConfigureAwait(false);

                if (completionError.Code != "anonymization.version_conflict")
                {
                    await FailAsync(progress, completionError.Code, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        else
        {
            var error = (OperationError)result.Value;

            if (error.Code != "anonymization.version_conflict")
            {
                await FailAsync(progress, error.Code, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// Запускает рабочий этап над неизменяемым артефактом и порциями данных.
    /// </summary>
    private async Task<Result<WorkflowOutcome, OperationError>> ProcessLargeAsync(
        WorkflowJob job,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        if (_largeScanner is null || _largeWriter is null)
        {
            return WorkflowErrors.Input("anonymization.processing_failed");
        }

        var manifest = LargeWorkflowManifest.Read(job.Payload);

        Result<LargeWorkflowOutcome, OperationError> result = job.Stage switch
        {
            WorkflowStage.Scanning => await _largeScanner.ScanAsync(manifest, progress, cancellationToken).ConfigureAwait(false),
            WorkflowStage.Exporting => await _largeWriter.ExportAsync(manifest, progress, cancellationToken).ConfigureAwait(false),
            WorkflowStage.Restoring => await _largeWriter.RestoreAsync(manifest, progress, cancellationToken).ConfigureAwait(false),
            _ => WorkflowErrors.Conflict("anonymization.invalid_stage")
        };

        if (result.Value is OperationError error)
        {
            return error;
        }

        var outcome = (LargeWorkflowOutcome)result.Value;

        if (outcome.Stage == WorkflowStage.NeedsReview &&
            LargeWorkflowManifest.IsLarge(outcome.Payload))
        {
            var updated = LargeWorkflowManifest.Read(outcome.Payload);

            if (updated.ResidualIssues.Count > 0)
            {
                ResidualReview.Merge(updated);

                return new WorkflowOutcome(
                    outcome.Stage,
                    updated.Serialize(),
                    outcome.ErrorCode);
            }
        }

        return new WorkflowOutcome(outcome.Stage, outcome.Payload, outcome.ErrorCode);
    }

    /// <summary>
    /// Удаляет новый артефакт только после проверки, что он не опубликован заданием.
    /// </summary>
    private async Task CleanupUnpublishedArtifactAsync(
        WorkflowJob job,
        WorkflowOutcome outcome)
    {
        if (_artifactStore is null || !LargeWorkflowManifest.IsLarge(outcome.Payload))
        {
            return;
        }

        try
        {
            var previous = LargeWorkflowManifest.Read(job.Payload);
            var proposed = LargeWorkflowManifest.Read(outcome.Payload);

            Guid? newArtifact = proposed.ExportId != previous.ExportId
                ? proposed.ExportId
                : proposed.RestoreIds.Count > previous.RestoreIds.Count ? proposed.RestoreIds[^1] : null;

            if (newArtifact is not Guid id)
            {
                return;
            }

            WorkflowJob? actual = await _store.GetAsync(job.OwnerId, job.Id, CancellationToken.None).ConfigureAwait(false);

            if (actual is not null && LargeWorkflowManifest.IsLarge(actual.Payload))
            {
                var stored = LargeWorkflowManifest.Read(actual.Payload);

                if (stored.ExportId == id || stored.RestoreIds.Contains(id))
                {
                    return;
                }
            }

            await _artifactStore.DeleteAsync(job.OwnerId, id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // При недоступности БД сохраняем закрытый артефакт, чтобы не удалить опубликованный файл.
        }
    }

    /// <summary>
    /// Проверяет исходный файл и формирует кандидатов для ревью.
    /// </summary>
    private async Task<Result<WorkflowOutcome, OperationError>> ScanAsync(
        WorkflowPayload payload,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        Result<bool, OperationError> scanResult = await _malwareScanner.ScanAsync(
            payload.Source.Content,
            cancellationToken).ConfigureAwait(false);

        if (scanResult.Value is OperationError malwareError)
        {
            return malwareError;
        }

        if (scanResult.Value is not true)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        if (!await progress.ReportAsync(10, cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<IReadOnlyList<DocumentTextSegment>, OperationError> parsed = ReadDocument(
            payload.Source,
            WorkflowInput.MaxTextLength,
            cancellationToken);

        if (parsed.Value is OperationError parseError)
        {
            return parseError;
        }

        var segments = (IReadOnlyList<DocumentTextSegment>)parsed.Value;

        payload.Segments = segments
            .Select(segment => new WorkflowSegment(segment.Index, segment.Text))
            .ToList();

        int totalLength = Math.Max(1, segments.Sum(segment => segment.Text.Length));
        int processedLength = 0;
        var scanResults = new Dictionary<string, ScannedTextDto>(StringComparer.Ordinal);

        foreach (DocumentTextSegment segment in segments)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<WorkflowSelection> candidates = await DetectAsync(
                segment.Index,
                segment.Text,
                scanResults,
                cancellationToken).ConfigureAwait(false);

            payload.Findings.AddRange(candidates);

            if (payload.Findings.Count > WorkflowInput.MaxFindings)
            {
                return WorkflowErrors.Input("anonymization.too_many_findings");
            }

            processedLength += segment.Text.Length;

            int percentage = 15 + processedLength * 80 / totalLength;

            if (!await progress.ReportAsync(percentage, cancellationToken).ConfigureAwait(false))
            {
                return LostLease();
            }
        }

        return new WorkflowOutcome(
            WorkflowStage.Review,
            payload.Serialize(),
            null);
    }

    /// <summary>
    /// Формирует маркеры и проверяет обезличенную копию перед выдачей.
    /// </summary>
    private async Task<Result<WorkflowOutcome, OperationError>> ExportAsync(
        WorkflowPayload payload,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        var textMap = new DocumentTextMap(payload.Segments);
        string projectTag = progress.Job.Id.ToString("N");

        Finding[] findings = payload.Selections
            .Select(selection => CreateFinding(
                selection with
                {
                    Start = textMap.GetGlobalStart(
                        selection.SegmentIndex,
                        selection.Start)
                }))
            .ToArray();

        Result<MarkerExportResult, OperationError> exportResult = _markerEngine.Export(
            textMap.Text,
            findings,
            projectTag,
            payload.Key,
            payload.Catalog);

        if (exportResult.Value is OperationError markerError)
        {
            return markerError;
        }

        var exported = (MarkerExportResult)exportResult.Value;

        payload.Catalog = exported.Entries.ToList();

        DocumentReplacement[] replacements = exported.Matches
            .Select(match => textMap.CreateReplacement(
                match.Start,
                match.Length,
                match.Marker))
            .ToArray();

        if (!await progress.ReportAsync(
                50,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<byte[], OperationError> rewritten = _documentAdapter.Rewrite(
            payload.Source.Content,
            payload.Source.Extension,
            replacements,
            cancellationToken);

        if (rewritten.Value is OperationError rewriteError)
        {
            return rewriteError;
        }

        byte[] output = (byte[])rewritten.Value;

        if (output.Length > WorkflowInput.MaxFileBytes)
        {
            return WorkflowErrors.Input("anonymization.output_too_large");
        }

        var exportedDocument = new WorkflowDocument(
            "anonymized" + payload.Source.Extension,
            payload.Source.Extension,
            output);

        if (!await progress.ReportAsync(55, cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<IReadOnlyList<DocumentTextSegment>, OperationError> parsed = ReadDocument(
            exportedDocument,
            WorkflowInput.MaxMarkedTextLength,
            cancellationToken);

        if (parsed.Value is OperationError parseError)
        {
            return parseError;
        }

        var outputSegments = (IReadOnlyList<DocumentTextSegment>)parsed.Value;

        Result<ResidualCheck, OperationError> residualResult = await CheckResidualsAsync(
            payload,
            outputSegments,
            projectTag,
            progress,
            cancellationToken).ConfigureAwait(false);

        if (residualResult.Value is OperationError residualError)
        {
            return residualError;
        }

        var residualCheck = (ResidualCheck)residualResult.Value;

        if (residualCheck.HasUnexpectedCandidates)
        {
            payload.Findings = payload.Findings
                .Concat(residualCheck.AdditionalFindings)
                .Distinct()
                .OrderBy(finding => finding.SegmentIndex)
                .ThenBy(finding => finding.Start)
                .ThenBy(finding => finding.Length)
                .ToList();

            if (payload.Findings.Count > WorkflowInput.MaxFindings)
            {
                return WorkflowErrors.Input("anonymization.too_many_findings");
            }
            // Никакой новый файл не публикуется при неожиданных находках.
            payload.Catalog.Clear();

            return new WorkflowOutcome(
                WorkflowStage.NeedsReview,
                payload.Serialize(),
                "anonymization.residual_candidates");
        }

        Result<bool, OperationError> malwareResult = await _malwareScanner.ScanAsync(
            output,
            cancellationToken).ConfigureAwait(false);

        if (malwareResult.Value is OperationError malwareError)
        {
            return malwareError;
        }

        if (malwareResult.Value is not true)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        payload.Exported = exportedDocument;

        return new WorkflowOutcome(
            WorkflowStage.Exported,
            payload.Serialize(),
            null);
    }

    /// <summary>
    /// Проверяет подлинность всех маркеров и восстанавливает значения.
    /// </summary>
    private async Task<Result<WorkflowOutcome, OperationError>> RestoreAsync(
        WorkflowPayload payload,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        WorkflowDocument? source = payload.PendingRestore;

        if (source is null)
        {
            return WorkflowErrors.Input("anonymization.restore_file_missing");
        }

        Result<bool, OperationError> malwareResult = await _malwareScanner.ScanAsync(
            source.Content,
            cancellationToken).ConfigureAwait(false);

        if (malwareResult.Value is OperationError malwareError)
        {
            return malwareError;
        }

        if (malwareResult.Value is not true)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        if (!await progress.ReportAsync(15, cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<IReadOnlyList<DocumentTextSegment>, OperationError> parsed = ReadDocument(
            source,
            WorkflowInput.MaxMarkedTextLength,
            cancellationToken);

        if (parsed.Value is OperationError parseError)
        {
            return parseError;
        }

        var segments = (IReadOnlyList<DocumentTextSegment>)parsed.Value;
        var textMap = new DocumentTextMap(segments
            .Select(segment => new WorkflowSegment(
                segment.Index,
                segment.Text))
            .ToArray());

        string projectTag = progress.Job.Id.ToString("N");

        MarkerRestoreResult result = _markerEngine.Restore(
            textMap.Text,
            projectTag,
            payload.Key,
            payload.Catalog);

        if (result.Errors.Count > 0)
        {
            return WorkflowErrors.Input("anonymization.invalid_marker");
        }

        if (result.Matches.Count == 0)
        {
            return WorkflowErrors.Input("anonymization.no_markers");
        }

        DocumentReplacement[] replacements = result.Matches
            .Select(match => textMap.CreateReplacement(
                match.Start,
                match.Length,
                match.Original))
            .ToArray();

        if (!await progress.ReportAsync(
                75,
                cancellationToken).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<byte[], OperationError> rewritten = _documentAdapter.Rewrite(
            source.Content,
            source.Extension,
            replacements,
            cancellationToken);

        if (rewritten.Value is OperationError rewriteError)
        {
            return rewriteError;
        }

        byte[] output = (byte[])rewritten.Value;

        if (output.Length > WorkflowInput.MaxFileBytes)
        {
            return WorkflowErrors.Input("anonymization.output_too_large");
        }

        malwareResult = await _malwareScanner.ScanAsync(
            output,
            cancellationToken).ConfigureAwait(false);

        if (malwareResult.Value is OperationError outputError)
        {
            return outputError;
        }

        if (malwareResult.Value is not true)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        payload.Restores.Add(new WorkflowDocument(
            "restored" + source.Extension,
            source.Extension,
            output));

        payload.PendingRestore = null;

        return new WorkflowOutcome(
            WorkflowStage.Restored,
            payload.Serialize(),
            null);
    }

    /// <summary>
    /// Сопоставляет повторный анализ обезличенной копии с явными отклонениями в ревью.
    /// </summary>
    private async Task<Result<ResidualCheck, OperationError>> CheckResidualsAsync(
        WorkflowPayload payload,
        IReadOnlyList<DocumentTextSegment> outputSegments,
        string projectTag,
        WorkflowProgress progress,
        CancellationToken cancellationToken)
    {
        Dictionary<ResidualKey, int> rejected = BuildRejectedCandidates(payload);

        var textMap = new DocumentTextMap(outputSegments
            .Select(segment => new WorkflowSegment(
                segment.Index,
                segment.Text))
            .ToArray());

        MarkerRestoreResult verification = _markerEngine.Restore(
            textMap.Text,
            projectTag,
            payload.Key,
            payload.Catalog);

        if (verification.Errors.Count > 0 ||
            verification.RestoredCount != payload.Selections.Count)
        {
            return WorkflowErrors.Input("anonymization.incomplete_export");
        }

        ILookup<int, DocumentReplacement> markerRanges = verification.Matches
            .Select(match => textMap.CreateReplacement(
                match.Start,
                match.Length,
                match.Original))
            .ToLookup(replacement => replacement.SegmentIndex);

        var originalSegments = payload.Segments.ToDictionary(
            segment => segment.Index,
            segment => segment.Text);

        var additionalFindings = new List<WorkflowSelection>();
        bool hasUnexpectedCandidates = false;
        int processed = 0;
        int candidateCount = 0;
        var scanResults = new Dictionary<string, ScannedTextDto>(StringComparer.Ordinal);

        foreach (DocumentTextSegment segment in outputSegments)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Исключаем только проверенные настоящие маркеры, не исходные данные.
            char[] masked = segment.Text.ToCharArray();

            DocumentReplacement[] ranges = markerRanges[segment.Index]
                .OrderBy(range => range.Start)
                .ToArray();

            foreach (DocumentReplacement range in ranges)
            {
                masked.AsSpan(
                    range.Start,
                    range.Length).Fill(' ');
            }

            string text = new string(masked);

            IReadOnlyList<WorkflowSelection> candidates = await DetectAsync(
                segment.Index,
                text,
                scanResults,
                cancellationToken).ConfigureAwait(false);

            candidateCount += candidates.Count;

            // Учитываем и подтверждённые отказы, и новые находки.
            if (candidateCount > WorkflowInput.MaxFindings * 2)
            {
                return WorkflowErrors.Input("anonymization.too_many_findings");
            }

            int rangeIndex = 0;
            int shift = 0;

            foreach (WorkflowSelection candidate in candidates)
            {
                while (rangeIndex < ranges.Length &&
                       ranges[rangeIndex].Start + ranges[rangeIndex].Length <= candidate.Start)
                {
                    shift += ranges[rangeIndex].Value.Length - ranges[rangeIndex].Length;
                    rangeIndex++;
                }
                var key = new ResidualKey(
                    segment.Index,
                    candidate.Category,
                    text.Substring(candidate.Start, candidate.Length));

                if (!rejected.TryGetValue(
                        key,
                        out int remaining) || remaining <= 0)
                {
                    hasUnexpectedCandidates = true;

                    bool crossesMarker = rangeIndex < ranges.Length &&
                        ranges[rangeIndex].Start < candidate.Start + candidate.Length;

                    int originalStart = checked(candidate.Start + shift);

                    if (!crossesMarker &&
                        originalSegments.TryGetValue(segment.Index, out string? original) &&
                        originalStart >= 0 &&
                        originalStart <= original.Length - candidate.Length &&
                        original.AsSpan(originalStart, candidate.Length).SequenceEqual(key.Value))
                    {
                        additionalFindings.Add(candidate with { Start = originalStart });
                    }

                    if (additionalFindings.Count > WorkflowInput.MaxFindings)
                    {
                        return WorkflowErrors.Input("anonymization.too_many_findings");
                    }

                    continue;
                }

                rejected[key] = remaining - 1;
            }

            processed++;

            int percentage = 60 + processed * 30 / Math.Max(1, outputSegments.Count);

            if (!await progress.ReportAsync(percentage, cancellationToken).ConfigureAwait(false))
            {
                return LostLease();
            }
        }


        return new ResidualCheck(
            hasUnexpectedCandidates,
            additionalFindings);
    }

    /// <summary>
    /// Подсчитывает кандидатов, сознательно оставленных пользователем без замены.
    /// </summary>
    private static Dictionary<ResidualKey, int> BuildRejectedCandidates(WorkflowPayload payload)
    {
        var segments = payload.Segments
            .ToDictionary(segment => segment.Index, segment => segment.Text);

        var rejected = new Dictionary<ResidualKey, int>();

        var selectedBySegment = payload.Selections
            .GroupBy(selection => selection.SegmentIndex)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(selection => selection.Start).ToArray());

        foreach (IGrouping<int, WorkflowSelection> group in payload.Findings.GroupBy(candidate => candidate.SegmentIndex))
        {
            selectedBySegment.TryGetValue(
                group.Key,
                out WorkflowSelection[]? selected);

            selected ??= [];
            int position = 0;

            foreach (WorkflowSelection candidate in group.OrderBy(item => item.Start))
            {
                while (position < selected.Length &&
                       selected[position].Start + selected[position].Length <= candidate.Start)
                {
                    position++;
                }

                if (position < selected.Length &&
                    selected[position].Start < candidate.Start + candidate.Length)
                {
                    continue;
                }

                string value = segments[candidate.SegmentIndex].Substring(
                    candidate.Start,
                    candidate.Length);

                var key = new ResidualKey(
                    candidate.SegmentIndex,
                    candidate.Category,
                    value);

                rejected.TryGetValue(
                    key,
                    out int count);

                rejected[key] = count + 1;
            }
        }

        return rejected;
    }

    /// <summary>
    /// Извлекает сегменты и проверяет суммарный объём текста.
    /// </summary>
    private Result<IReadOnlyList<DocumentTextSegment>, OperationError> ReadDocument(
        WorkflowDocument document,
        int maximumTextLength,
        CancellationToken cancellationToken)
    {
        // Каждая операция заново проверяет структуру формата.
        Result<IReadOnlyList<DocumentTextSegment>, OperationError> result = _documentAdapter.Read(
            document.Content,
            document.Extension,
            cancellationToken);

        if (result.Value is OperationError error)
        {
            return error;
        }

        var segments = (IReadOnlyList<DocumentTextSegment>)result.Value;

        if (segments.Sum(segment => (long)segment.Text.Length) > maximumTextLength ||
            segments.Select(segment => segment.Index).Distinct().Count() != segments.Count)
        {
            return WorkflowErrors.Input("anonymization.text_too_large");
        }

        return result;
    }

    /// <summary>
    /// Запускает штатный поиск для одного сегмента и возвращает локальные координаты.
    /// </summary>
    private async Task<IReadOnlyList<WorkflowSelection>> DetectAsync(
        int segmentIndex,
        string text,
        Dictionary<string, ScannedTextDto> scanResults,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Повторяющиеся значения ячеек имеют одинаковые локальные координаты. Кэш ограничен этапом задания.
        if (!scanResults.TryGetValue(
                text,
                out ScannedTextDto? result))
        {
            result = await _scanHandler.HandleAsync(
                new ScanTextQuery(text),
                cancellationToken).ConfigureAwait(false);

            if (scanResults.Count < WorkflowInput.MaxCachedScanResults)
            {
                scanResults.Add(
                    text,
                    result);
            }
        }

        return result.Findings.Select(finding => new WorkflowSelection(
            segmentIndex,
            checked((int)finding.Start),
            checked((int)finding.Length),
            finding.Category)).ToArray();
    }

    /// <summary>
    /// Преобразует проверенный выбранный диапазон в доменную находку.
    /// </summary>
    private static Finding CreateFinding(WorkflowSelection selection)
    {
        if (TextRange.TryCreate(
                selection.Start,
                selection.Length,
                out TextRange range,
                out _) &&
            Finding.TryCreate(
                range,
                selection.Category,
                out Finding finding,
                out _))
        {
            return finding;
        }

        throw new InvalidOperationException("Сохранённый диапазон недопустим.");
    }

    /// <summary>
    /// Формирует типизированный отказ для потерянной рабочей аренды.
    /// </summary>
    private static OperationError LostLease()
    {
        return WorkflowErrors.Conflict("anonymization.version_conflict");
    }

    /// <summary>
    /// Сохраняет безопасный код отказа без публикации двусмысленного результата.
    /// </summary>
    private static async Task FailAsync(
        WorkflowProgress progress,
        string code,
        CancellationToken cancellationToken)
    {
        await progress.SaveAsync(
            WorkflowStage.Failed,
            progress.Job.Progress,
            progress.Job.Payload,
            code,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Содержит итог обработки и снимок для сохранения.
    /// </summary>
    private sealed record WorkflowOutcome(WorkflowStage Stage, byte[] Payload, string? ErrorCode);

    /// <summary>
    /// Содержит результат повторного анализа и новые кандидаты.
    /// </summary>
    private sealed record ResidualCheck(bool HasUnexpectedCandidates, List<WorkflowSelection> AdditionalFindings);

    /// <summary>
    /// Идентифицирует явно оставленный кандидат по сегменту, категории и значению.
    /// </summary>
    private sealed record ResidualKey(int SegmentIndex, EntityCategory Category, string Value);
}

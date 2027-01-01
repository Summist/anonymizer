using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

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
/// Формирует и проверяет большие выходные документы без загрузки целого файла или каталога в память.
/// </summary>
internal sealed class LargeWorkflowWriter
{
    private const int MaximumPrefetchSegments = 512;
    private const int MaximumPrefetchCharacters = 1_000_000;
    private const int MaximumPrefetchFindings = 512;

    private readonly IWorkflowArtifactStore _artifacts;
    private readonly IWorkflowBatchStore _batches;
    private readonly IStreamingDocumentAdapter _documents;
    private readonly IWorkflowMalwareScanner _scanner;
    private readonly IWorkflowMarkerCatalog _markerCatalog;
    private readonly ScanTextQueryHandler _scanHandler;

    internal LargeWorkflowWriter(
        IWorkflowArtifactStore artifacts,
        IWorkflowBatchStore batches,
        IStreamingDocumentAdapter documents,
        IWorkflowMalwareScanner scanner,
        IWorkflowMarkerCatalog markerCatalog,
        IEnumerable<IEntityDetector> detectors)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(markerCatalog);
        ArgumentNullException.ThrowIfNull(detectors);

        _artifacts = artifacts;
        _batches = batches;
        _documents = documents;
        _scanner = scanner;
        _markerCatalog = markerCatalog;
        _scanHandler = new ScanTextQueryHandler(detectors);
    }

    /// <summary>
    /// Фиксирует выбранные замены, проверяет выходной файл и возвращает ссылку для атомарной публикации.
    /// </summary>
    internal async Task<Result<LargeWorkflowOutcome, OperationError>> ExportAsync(
        LargeWorkflowManifest manifest,
        WorkflowProgress progress,
        CancellationToken token)
    {
        if (manifest.AnalysisSetId is not Guid analysisSetId ||
            progress.Job.LeaseId is not Guid leaseId)
        {
            return LostLease();
        }

        var scope = new WorkflowMarkerScope(
            progress.Job.OwnerId,
            progress.Job.Id,
            leaseId,
            leaseId);

        var markerEngine = new BatchedMarkerEngine(
            _markerCatalog,
            scope,
            manifest.Key);

        var review = new LargeWorkflowSelectionReader(
            _batches,
            scope,
            manifest,
            analysisSetId);

        using var replacements = new LargeWorkflowReplacementBatches(
            _batches,
            scope);

        OperationError? preparationError = await PrepareExportAsync(
            manifest,
            review,
            replacements,
            markerEngine,
            progress,
            token).ConfigureAwait(false);

        if (preparationError is not null)
        {
            return preparationError;
        }

        Result<WorkflowArtifact, OperationError> created = await _artifacts.CreateAsync(
            scope.OwnerId,
            null,
            [],
            token).ConfigureAwait(false);

        if (created.Value is OperationError creationError)
        {
            return creationError;
        }

        var artifact = (WorkflowArtifact)created.Value;
        bool verified = false;

        try
        {
            Result<WorkflowArtifact, OperationError> rewritten = await RewriteAsync(
                scope.OwnerId,
                manifest.SourceId,
                manifest.Extension,
                artifact.Id,
                replacements,
                manifest.SegmentCount,
                progress,
                startPercentage: 40,
                endPercentage: 55,
                token).ConfigureAwait(false);

            if (rewritten.Value is OperationError rewriteError)
            {
                return rewriteError;
            }

            if (!await progress.ReportDetailedAsync(
                55,
                "verify",
                0,
                manifest.SegmentCount,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            OperationError? verificationError = await VerifyExportAsync(
                scope.OwnerId,
                artifact.Id,
                manifest,
                review,
                replacements,
                markerEngine,
                progress,
                token).ConfigureAwait(false);

            if (verificationError is not null)
            {
                return verificationError;
            }

            if (!await progress.ReportDetailedAsync(
                90,
                "malware",
                0,
                1,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            OperationError? malwareError = await CheckMalwareAsync(
                scope.OwnerId,
                artifact.Id,
                token).ConfigureAwait(false);

            if (malwareError is not null)
            {
                return malwareError;
            }

            if (!await progress.ReportDetailedAsync(
                95,
                "malware",
                1,
                1,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            manifest.ExportId = artifact.Id;
            manifest.CatalogSetId = leaseId;

            byte[] payload = manifest.Serialize();

            verified = true;

            return new LargeWorkflowOutcome(
                WorkflowStage.Exported,
                payload);
        }
        finally
        {
            if (!verified)
            {
                await DeleteUnpublishedAsync(
                    scope.OwnerId,
                    artifact.Id).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Проверяет все маркеры загруженного ответа до записи и сверяет восстановленный документ с ожидаемым текстом.
    /// </summary>
    internal async Task<Result<LargeWorkflowOutcome, OperationError>> RestoreAsync(
        LargeWorkflowManifest manifest,
        WorkflowProgress progress,
        CancellationToken token)
    {
        if (manifest.CatalogSetId is not Guid catalogSetId ||
            manifest.PendingRestoreId is not Guid sourceId ||
            manifest.PendingRestoreExtension is not string extension ||
            progress.Job.LeaseId is not Guid leaseId)
        {
            return WorkflowErrors.Input("anonymization.restore_file_missing");
        }

        var scope = new WorkflowMarkerScope(
            progress.Job.OwnerId,
            progress.Job.Id,
            catalogSetId,
            leaseId);

        if (!await progress.ReportDetailedAsync(
            0,
            "malware",
            0,
            1,
            token).ConfigureAwait(false))
        {
            return LostLease();
        }

        OperationError? inputMalwareError = await CheckMalwareAsync(
            scope.OwnerId,
            sourceId,
            token).ConfigureAwait(false);

        if (inputMalwareError is not null)
        {
            return inputMalwareError;
        }

        if (!await progress.ReportDetailedAsync(
            10,
            "restore",
            0,
            null,
            token).ConfigureAwait(false))
        {
            return LostLease();
        }

        var markerEngine = new BatchedMarkerEngine(
            _markerCatalog,
            scope,
            manifest.Key);

        using var replacements = new LargeWorkflowReplacementBatches(
            _batches,
            scope);

        Result<RestorePreparation, OperationError> preparation = await PrepareRestoreAsync(
            scope.OwnerId,
            sourceId,
            extension,
            replacements,
            markerEngine,
            progress,
            token).ConfigureAwait(false);

        if (preparation.Value is OperationError preparationError)
        {
            return preparationError;
        }

        var prepared = (RestorePreparation)preparation.Value;

        Result<WorkflowArtifact, OperationError> created = await _artifacts.CreateAsync(
            scope.OwnerId,
            null,
            [],
            token).ConfigureAwait(false);

        if (created.Value is OperationError creationError)
        {
            return creationError;
        }

        var artifact = (WorkflowArtifact)created.Value;
        bool verified = false;

        try
        {
            Result<WorkflowArtifact, OperationError> rewritten = await RewriteAsync(
                scope.OwnerId,
                sourceId,
                extension,
                artifact.Id,
                replacements,
                prepared.SegmentCount,
                progress,
                startPercentage: 45,
                endPercentage: 70,
                token).ConfigureAwait(false);

            if (rewritten.Value is OperationError rewriteError)
            {
                return rewriteError;
            }

            if (!await progress.ReportDetailedAsync(
                70,
                "verify",
                0,
                prepared.SegmentCount,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            OperationError? verificationError = await VerifyRestoreAsync(
                scope.OwnerId,
                artifact.Id,
                extension,
                prepared,
                progress,
                token).ConfigureAwait(false);

            if (verificationError is not null)
            {
                return verificationError;
            }

            if (!await progress.ReportDetailedAsync(
                90,
                "malware",
                0,
                1,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            OperationError? outputMalwareError = await CheckMalwareAsync(
                scope.OwnerId,
                artifact.Id,
                token).ConfigureAwait(false);

            if (outputMalwareError is not null)
            {
                return outputMalwareError;
            }

            if (!await progress.ReportDetailedAsync(
                95,
                "malware",
                1,
                1,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            manifest.RestoreIds.Add(artifact.Id);
            manifest.RestoreSourceIds.Add(sourceId);
            manifest.LastRestoreExtension = extension;
            manifest.PendingRestoreId = null;
            manifest.PendingRestoreExtension = null;

            byte[] payload = manifest.Serialize();

            verified = true;

            return new LargeWorkflowOutcome(
                WorkflowStage.Restored,
                payload);
        }
        finally
        {
            if (!verified)
            {
                await DeleteUnpublishedAsync(
                    scope.OwnerId,
                    artifact.Id).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Формирует замены по зафиксированному серверному выбору в порядке исходных сегментов.
    /// </summary>
    private static async Task<OperationError?> PrepareExportAsync(
        LargeWorkflowManifest manifest,
        LargeWorkflowSelectionReader review,
        LargeWorkflowReplacementBatches replacements,
        BatchedMarkerEngine markerEngine,
        WorkflowProgress progress,
        CancellationToken token)
    {
        long processed = 0;
        int characters = 0;
        int findings = 0;

        var group = new List<ExportSegment>(MaximumPrefetchSegments);

        if (!await progress.ReportDetailedAsync(
            0,
            "prepare",
            0,
            manifest.SegmentCount,
            token).ConfigureAwait(false))
        {
            return LostLease();
        }

        async Task<OperationError?> FlushGroupAsync()
        {
            if (group.Count == 0)
            {
                return null;
            }

            // Один пакет охватывает несколько ячеек/строк, но только проверенные локальные диапазоны.
            OperationError? prefetchError = await markerEngine.PrefetchExportAsync(
                group.SelectMany(segment => segment.Selected.Select(finding => new WorkflowMarkerValue(
                    finding.Category,
                    segment.Segment.Text.Substring(
                        (int)finding.Range.Start,
                        (int)finding.Range.Length)))),
                token).ConfigureAwait(false);

            if (prefetchError is not null)
            {
                return prefetchError;
            }

            foreach (ExportSegment segment in group)
            {
                Result<MarkerBatchExportResult, OperationError> result = await markerEngine.ExportAsync(
                    segment.Segment.Text,
                    segment.Selected,
                    token).ConfigureAwait(false);

                if (result.Value is OperationError error)
                {
                    return error;
                }

                var exported = (MarkerBatchExportResult)result.Value;

                foreach (MarkerExportMatch match in exported.Matches)
                {
                    OperationError? saveError = await replacements.AppendAsync(
                        new DocumentReplacement(
                            segment.Segment.Index,
                            match.Start,
                            match.Length,
                            match.Marker),
                        token).ConfigureAwait(false);

                    if (saveError is not null)
                    {
                        return saveError;
                    }
                }

                processed++;
            }

            group.Clear();

            characters = 0;
            findings = 0;

            int percentage = Percentage(
                processed,
                manifest.SegmentCount,
                0,
                40);

            if (!await progress.ReportDetailedAsync(
                percentage,
                "prepare",
                processed,
                manifest.SegmentCount,
                token).ConfigureAwait(false))
            {
                return LostLease();
            }

            return null;
        }

        await foreach (ReviewedWorkflowSegment reviewed in review.ReadAsync(token).ConfigureAwait(false))
        {
            Finding[] selected = reviewed.Findings
                .Where(finding => finding.Selected)
                .Select(finding => CreateFinding(finding.Finding))
                .OrderBy(finding => finding.Range.Start)
                .ToArray();

            long previousEnd = 0;

            foreach (Finding finding in selected)
            {
                if (finding.Range.Start < previousEnd)
                {
                    return WorkflowErrors.Input(MarkerErrorCodes.InvalidSelection);
                }

                previousEnd = finding.Range.End;
            }

            if (group.Count >= MaximumPrefetchSegments ||
                (long)characters + reviewed.Segment.Text.Length > MaximumPrefetchCharacters ||
                (long)findings + selected.Length > MaximumPrefetchFindings)
            {
                OperationError? groupError = await FlushGroupAsync().ConfigureAwait(false);

                if (groupError is not null)
                {
                    return groupError;
                }
            }

            group.Add(new ExportSegment(
                reviewed.Segment,
                selected));

            characters += reviewed.Segment.Text.Length;
            findings += selected.Length;
        }

        OperationError? finalError = await FlushGroupAsync().ConfigureAwait(false);

        if (finalError is not null)
        {
            return finalError;
        }

        if (replacements.Count != manifest.SelectedCount)
        {
            return IncompleteExport();
        }

        return await replacements.FlushAsync(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Проверяет полное содержимое неизменяемого артефакта без буферизации файла.
    /// </summary>
    private async Task<OperationError?> CheckMalwareAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken token)
    {
        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            ownerId,
            artifactId,
            token).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var stream = (Stream)opened.Value;

        if (!stream.CanRead || !stream.CanSeek)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        stream.Position = 0;

        Result<bool, OperationError> scanned = await _scanner.ScanAsync(
            stream,
            token).ConfigureAwait(false);

        if (scanned.Value is OperationError error)
        {
            return error;
        }

        if (scanned.Value is not true || stream.Position != stream.Length)
        {
            return WorkflowErrors.Input("anonymization.scanner_unavailable");
        }

        return null;
    }

    /// <summary>
    /// Переписывает исходный артефакт в отдельный зашифрованный поток и сверяет полные счётчики.
    /// </summary>
    private async Task<Result<WorkflowArtifact, OperationError>> RewriteAsync(
        Guid ownerId,
        Guid sourceId,
        string extension,
        Guid outputId,
        LargeWorkflowReplacementBatches replacements,
        long segmentCount,
        WorkflowProgress progress,
        int startPercentage,
        int endPercentage,
        CancellationToken token)
    {
        if (!await progress.ReportDetailedAsync(
            startPercentage,
            "write",
            0,
            segmentCount,
            token).ConfigureAwait(false))
        {
            return LostLease();
        }

        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            ownerId,
            sourceId,
            token).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var source = (Stream)opened.Value;
        await using var destination = new WorkflowArtifactWriteStream(
            _artifacts,
            ownerId,
            outputId);

        bool leaseLost = false;

        Result<DocumentWriteSummary, OperationError> written = await _documents.RewriteAsync(
            source,
            extension,
            destination,
            replacements.ReadAsync(token),
            async (processed, cancellationToken) =>
            {
                if (processed > segmentCount)
                {
                    throw ReadInterrupted();
                }

                int percentage = Percentage(
                    processed,
                    segmentCount,
                    startPercentage,
                    endPercentage - startPercentage);

                if (!await progress.ReportDetailedAsync(
                    percentage,
                    "write",
                    processed,
                    segmentCount,
                    cancellationToken).ConfigureAwait(false))
                {
                    leaseLost = true;

                    throw ReadInterrupted();
                }
            },
            token).ConfigureAwait(false);

        if (leaseLost)
        {
            return LostLease();
        }

        if (written.Value is OperationError error)
        {
            return error;
        }

        var summary = (DocumentWriteSummary)written.Value;

        if (summary.SegmentCount != segmentCount ||
            summary.ReplacementsApplied != replacements.Count)
        {
            return IncompleteExport();
        }

        return await destination.CompleteAsync(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Повторно разбирает фактический экспорт и проверяет каждый сегмент, маркер и оставшийся кандидат.
    /// </summary>
    private async Task<OperationError?> VerifyExportAsync(
        Guid ownerId,
        Guid artifactId,
        LargeWorkflowManifest manifest,
        LargeWorkflowSelectionReader review,
        LargeWorkflowReplacementBatches replacements,
        BatchedMarkerEngine markerEngine,
        WorkflowProgress progress,
        CancellationToken token)
    {
        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            ownerId,
            artifactId,
            token).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var output = (Stream)opened.Value;

        await using IAsyncEnumerator<ReviewedWorkflowSegment> originals = review.ReadAsync(token)
            .GetAsyncEnumerator(token);

        await using IAsyncEnumerator<DocumentReplacement> expected = replacements.ReadAsync(token)
            .GetAsyncEnumerator(token);

        bool hasReplacement = await expected.MoveNextAsync().ConfigureAwait(false);

        var cache = new WorkflowScanResultCache(_scanHandler);

        OperationError? verificationError = null;
        long processed = 0;
        long markerCount = 0;

        Result<DocumentReadSummary, OperationError> result = await ReadWithPrefetchAsync(
            output,
            manifest.Extension,
            markerEngine,
            publishedOnly: false,
            async (segment, cancellationToken) =>
            {
                if (!await originals.MoveNextAsync().ConfigureAwait(false) ||
                    originals.Current.Segment.Index != segment.Index)
                {
                    verificationError = IncompleteExport();

                    throw ReadInterrupted();
                }

                ReviewedWorkflowSegment original = originals.Current;

                var matches = new List<MarkerExportMatch>();

                while (hasReplacement && expected.Current.SegmentIndex == segment.Index)
                {
                    DocumentReplacement replacement = expected.Current;

                    matches.Add(new MarkerExportMatch(
                        replacement.Start,
                        replacement.Length,
                        replacement.Value));

                    hasReplacement = await expected.MoveNextAsync().ConfigureAwait(false);
                }

                if (hasReplacement && expected.Current.SegmentIndex < segment.Index)
                {
                    verificationError = IncompleteExport();

                    throw ReadInterrupted();
                }

                string expectedText = ApplyMarkers(
                    original.Segment.Text,
                    matches);

                string normalized = NormalizeOutput(
                    expectedText,
                    manifest.Extension);

                if (!string.Equals(
                    normalized,
                    segment.Text,
                    StringComparison.Ordinal))
                {
                    verificationError = IncompleteExport();

                    throw ReadInterrupted();
                }

                // Для CSV единственное разрешённое изменение текста — защитный апостроф.
                // Координаты маркеров и остаточных находок проверяются без этого префикса.
                string verificationText = segment.Text;

                if (normalized.Length != expectedText.Length)
                {
                    verificationText = segment.Text[1..];
                }

                Result<MarkerBatchRestoreResult, OperationError> verified = await markerEngine.VerifyAsync(
                    verificationText,
                    matches,
                    cancellationToken).ConfigureAwait(false);

                if (verified.Value is OperationError markerError)
                {
                    verificationError = markerError;

                    throw ReadInterrupted();
                }

                var restored = (MarkerBatchRestoreResult)verified.Value;

                if (!string.Equals(
                    original.Segment.Text,
                    restored.Text,
                    StringComparison.Ordinal))
                {
                    verificationError = IncompleteExport();

                    throw ReadInterrupted();
                }

                if (!await CheckResidualAsync(
                    original,
                    verificationText,
                    restored.Matches,
                    cache,
                    cancellationToken).ConfigureAwait(false))
                {
                    verificationError = WorkflowErrors.Input("anonymization.residual_candidates");

                    throw ReadInterrupted();
                }

                markerCount += restored.RestoredCount;
                processed++;

                int percentage = Percentage(
                    processed,
                    manifest.SegmentCount,
                    55,
                    35);

                if ((processed % 64 == 0 || processed == manifest.SegmentCount) &&
                    !await progress.ReportDetailedAsync(
                        percentage,
                        "verify",
                        processed,
                        manifest.SegmentCount,
                        cancellationToken).ConfigureAwait(false))
                {
                    verificationError = LostLease();

                    throw ReadInterrupted();
                }
            },
            token).ConfigureAwait(false);

        if (verificationError is not null)
        {
            return verificationError;
        }

        if (result.Value is OperationError readError)
        {
            return readError;
        }

        if (hasReplacement ||
            await originals.MoveNextAsync().ConfigureAwait(false) ||
            processed != manifest.SegmentCount ||
            markerCount != manifest.SelectedCount)
        {
            return IncompleteExport();
        }

        return null;
    }

    /// <summary>
    /// Читает ограниченную группу сегментов и объединяет запросы их маркеров перед проверкой.
    /// </summary>
    private async Task<Result<DocumentReadSummary, OperationError>> ReadWithPrefetchAsync(
        Stream source,
        string extension,
        BatchedMarkerEngine markerEngine,
        bool publishedOnly,
        Func<DocumentTextSegment, CancellationToken, ValueTask> process,
        CancellationToken token)
    {
        var group = new List<DocumentTextSegment>(MaximumPrefetchSegments);

        int characters = 0;
        OperationError? prefetchError = null;

        async ValueTask FlushGroupAsync(CancellationToken cancellationToken)
        {
            if (group.Count == 0)
            {
                return;
            }

            prefetchError = await markerEngine.PrefetchRestoreAsync(
                group.Select(segment => segment.Text),
                publishedOnly,
                cancellationToken).ConfigureAwait(false);

            if (prefetchError is not null)
            {
                throw ReadInterrupted();
            }

            foreach (DocumentTextSegment segment in group)
            {
                await process(
                    segment,
                    cancellationToken).ConfigureAwait(false);
            }

            group.Clear();

            characters = 0;
        }

        try
        {
            Result<DocumentReadSummary, OperationError> result = await _documents.ReadAsync(
                source,
                extension,
                async (segment, cancellationToken) =>
                {
                    if (group.Count >= MaximumPrefetchSegments ||
                        (long)characters + segment.Text.Length > MaximumPrefetchCharacters)
                    {
                        await FlushGroupAsync(cancellationToken).ConfigureAwait(false);
                    }

                    group.Add(segment);

                    characters += segment.Text.Length;
                },
                token).ConfigureAwait(false);

            if (prefetchError is not null)
            {
                return prefetchError;
            }

            if (result.Value is OperationError error)
            {
                return error;
            }

            await FlushGroupAsync(token).ConfigureAwait(false);

            return result;
        }
        catch (InvalidDataException)
        {
            // Callback хранит точную типизированную причину ожидаемого отказа.
            // Исключение используется только чтобы остановить чтение потока.
            return prefetchError ?? WorkflowErrors.Input("anonymization.invalid_document");
        }
    }

    /// <summary>
    /// Сопоставляет остаточные находки только с точными ранее отклонёнными диапазонами исходного сегмента.
    /// </summary>
    private static async Task<bool> CheckResidualAsync(
        ReviewedWorkflowSegment original,
        string output,
        IReadOnlyList<MarkerRestoreMatch> markers,
        WorkflowScanResultCache cache,
        CancellationToken token)
    {
        HashSet<ResidualRange> rejected = BuildRejected(original);

        string masked = output;

        if (markers.Count > 0)
        {
            char[] chars = output.ToCharArray();

            foreach (MarkerRestoreMatch marker in markers)
            {
                chars.AsSpan(
                    marker.Start,
                    marker.Length).Fill(' ');
            }

            masked = new string(chars);

            chars.AsSpan().Clear();
        }

        if (string.IsNullOrWhiteSpace(masked))
        {
            return true;
        }

        IReadOnlyList<FindingDto> findings = await cache.GetAsync(
            masked,
            token).ConfigureAwait(false);

        long shift = 0;
        int markerIndex = 0;

        foreach (FindingDto finding in findings)
        {
            token.ThrowIfCancellationRequested();

            while (markerIndex < markers.Count &&
                   markers[markerIndex].Start + markers[markerIndex].Length <= finding.Start)
            {
                MarkerRestoreMatch marker = markers[markerIndex];

                shift += marker.Original.Length - (long)marker.Length;
                markerIndex++;
            }

            bool crossesMarker = markerIndex < markers.Count &&
                markers[markerIndex].Start < finding.Start + finding.Length;

            long originalStart = finding.Start + shift;

            if (crossesMarker ||
                originalStart < 0 ||
                finding.Length <= 0 ||
                originalStart > original.Segment.Text.Length - finding.Length ||
                !rejected.Contains(new ResidualRange(
                    (int)originalStart,
                    (int)finding.Length,
                    finding.Category)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Собирает точные оставленные пользователем кандидаты, не пересекающие выбранные замены.
    /// </summary>
    private static HashSet<ResidualRange> BuildRejected(ReviewedWorkflowSegment segment)
    {
        BatchFinding[] selected = segment.Findings
            .Where(item => item.Selected)
            .Select(item => item.Finding)
            .OrderBy(item => item.Start)
            .ToArray();

        var rejected = new HashSet<ResidualRange>();
        int selectedIndex = 0;

        foreach (BatchFinding finding in segment.Findings
            .Where(item => !item.Selected)
            .Select(item => item.Finding)
            .OrderBy(item => item.Start))
        {
            while (selectedIndex < selected.Length &&
                   selected[selectedIndex].Start + selected[selectedIndex].Length <= finding.Start)
            {
                selectedIndex++;
            }

            if (selectedIndex < selected.Length &&
                selected[selectedIndex].Start < finding.Start + finding.Length)
            {
                continue;
            }

            rejected.Add(new ResidualRange(
                finding.Start,
                finding.Length,
                finding.Category));
        }

        return rejected;
    }

    /// <summary>
    /// Проверяет маркеры всего входного файла и сохраняет ограниченные порции локальных восстановлений.
    /// </summary>
    private async Task<Result<RestorePreparation, OperationError>> PrepareRestoreAsync(
        Guid ownerId,
        Guid artifactId,
        string extension,
        LargeWorkflowReplacementBatches replacements,
        BatchedMarkerEngine markerEngine,
        WorkflowProgress progress,
        CancellationToken token)
    {
        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            ownerId,
            artifactId,
            token).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var source = (Stream)opened.Value;
        using var digest = new SegmentDigest();

        OperationError? preparationError = null;
        long segmentCount = 0;

        Result<DocumentReadSummary, OperationError> result = await ReadWithPrefetchAsync(
            source,
            extension,
            markerEngine,
            publishedOnly: true,
            async (segment, cancellationToken) =>
            {
                Result<MarkerBatchRestoreResult, OperationError> restored = await markerEngine.RestoreAsync(
                    segment.Text,
                    publishedOnly: true,
                    cancellationToken).ConfigureAwait(false);

                if (restored.Value is OperationError error)
                {
                    preparationError = error;

                    throw ReadInterrupted();
                }

                var batch = (MarkerBatchRestoreResult)restored.Value;

                foreach (MarkerRestoreMatch match in batch.Matches)
                {
                    OperationError? saveError = await replacements.AppendAsync(
                        new DocumentReplacement(
                            segment.Index,
                            match.Start,
                            match.Length,
                            match.Original),
                        cancellationToken).ConfigureAwait(false);

                    if (saveError is not null)
                    {
                        preparationError = saveError;

                        throw ReadInterrupted();
                    }
                }

                digest.Append(
                    segment.Index,
                    NormalizeOutput(
                        batch.Text,
                        extension));

                segmentCount++;

                // Для XLSX позиция ZIP-потока произвольна, поэтому показываем
                // только фазу и фактическое число полностью проверенных сегментов.
                if (segmentCount % 64 == 0)
                {
                    int percentage = 10;

                    if (extension is ".txt" or ".md" or ".csv" && source.CanSeek)
                    {
                        percentage = Percentage(
                            source.Position,
                            source.Length,
                            10,
                            35);
                    }

                    if (!await progress.ReportDetailedAsync(
                        percentage,
                        "restore",
                        segmentCount,
                        null,
                        cancellationToken).ConfigureAwait(false))
                    {
                        preparationError = LostLease();

                        throw ReadInterrupted();
                    }
                }
            },
            token).ConfigureAwait(false);

        if (preparationError is not null)
        {
            return preparationError;
        }

        if (result.Value is OperationError readError)
        {
            return readError;
        }

        if (replacements.Count == 0)
        {
            return WorkflowErrors.Input("anonymization.no_markers");
        }

        var summary = (DocumentReadSummary)result.Value;

        if (summary.SegmentCount != segmentCount)
        {
            return IncompleteExport();
        }

        OperationError? finalError = await replacements.FlushAsync(token).ConfigureAwait(false);

        if (finalError is not null)
        {
            return finalError;
        }

        if (!await progress.ReportDetailedAsync(
            45,
            "restore",
            segmentCount,
            segmentCount,
            token).ConfigureAwait(false))
        {
            return LostLease();
        }

        return new RestorePreparation(
            segmentCount,
            digest.Complete());
    }

    /// <summary>
    /// Сверяет все фактически записанные сегменты с хешем ожидаемого восстановления и счётчиком.
    /// </summary>
    private async Task<OperationError?> VerifyRestoreAsync(
        Guid ownerId,
        Guid artifactId,
        string extension,
        RestorePreparation expected,
        WorkflowProgress progress,
        CancellationToken token)
    {
        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(
            ownerId,
            artifactId,
            token).ConfigureAwait(false);

        if (opened.Value is OperationError openError)
        {
            return openError;
        }

        await using var source = (Stream)opened.Value;
        using var digest = new SegmentDigest();

        long segmentCount = 0;
        bool leaseLost = false;

        Result<DocumentReadSummary, OperationError> result = await _documents.ReadAsync(
            source,
            extension,
            async (segment, cancellationToken) =>
            {
                digest.Append(
                    segment.Index,
                    segment.Text);

                segmentCount++;

                int percentage = Percentage(
                    segmentCount,
                    expected.SegmentCount,
                    70,
                    20);

                if (segmentCount > expected.SegmentCount)
                {
                    throw ReadInterrupted();
                }

                if ((segmentCount % 64 == 0 || segmentCount == expected.SegmentCount) &&
                    !await progress.ReportDetailedAsync(
                        percentage,
                        "verify",
                        segmentCount,
                        expected.SegmentCount,
                        cancellationToken).ConfigureAwait(false))
                {
                    leaseLost = true;

                    throw ReadInterrupted();
                }
            },
            token).ConfigureAwait(false);

        if (leaseLost)
        {
            return LostLease();
        }

        if (result.Value is OperationError error)
        {
            return error;
        }

        if (segmentCount != expected.SegmentCount ||
            !CryptographicOperations.FixedTimeEquals(
                expected.Digest,
                digest.Complete()))
        {
            return IncompleteExport();
        }

        return null;
    }

    /// <summary>
    /// Вычисляет ожидаемый текст одного сегмента из проверенного упорядоченного списка замен.
    /// </summary>
    private static string ApplyMarkers(
        string source,
        List<MarkerExportMatch> replacements)
    {
        if (replacements.Count == 0)
        {
            return source;
        }

        var output = new StringBuilder();
        int cursor = 0;

        foreach (MarkerExportMatch replacement in replacements)
        {
            if (replacement.Start < cursor ||
                replacement.Length <= 0 ||
                replacement.Start > source.Length - replacement.Length)
            {
                throw new InvalidDataException("Сохранённая замена повреждена.");
            }

            output.Append(source.AsSpan(
                cursor,
                replacement.Start - cursor));

            output.Append(replacement.Marker);

            if (output.Length > BatchedMarkerEngine.MaximumBatchTextLength)
            {
                throw new InvalidDataException("Длина заменённого сегмента превышает лимит.");
            }

            cursor = replacement.Start + replacement.Length;
        }

        output.Append(source.AsSpan(cursor));

        if (output.Length > BatchedMarkerEngine.MaximumBatchTextLength)
        {
            throw new InvalidDataException("Длина заменённого сегмента превышает лимит.");
        }

        return output.ToString();
    }

    /// <summary>
    /// Учитывает точное защитное преобразование формул CSV при записи.
    /// </summary>
    private static string NormalizeOutput(
        string text,
        string extension)
    {
        if (!string.Equals(
                extension,
                ".csv",
                StringComparison.OrdinalIgnoreCase) ||
            text.Length == 0)
        {
            return text;
        }

        if (text[0] is '\t' or '\r' or '\n')
        {
            return "'" + text;
        }

        int index = 0;

        while (index < text.Length &&
               (char.IsWhiteSpace(text[index]) ||
                char.GetUnicodeCategory(text[index]) == UnicodeCategory.Format))
        {
            index++;
        }

        if (index < text.Length &&
            text[index] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠')
        {
            return "'" + text;
        }

        return text;
    }

    /// <summary>
    /// Удаляет неопубликованный приватный артефакт даже после отмены рабочей операции.
    /// </summary>
    private async Task DeleteUnpublishedAsync(
        Guid ownerId,
        Guid artifactId)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        try
        {
            await _artifacts.DeleteAsync(
                ownerId,
                artifactId,
                deadline.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Незавершённый или несвязанный артефакт остаётся зашифрованным и не публикуется.
            // Его удаляет общий механизм очистки артефактов.
        }
    }

    /// <summary>
    /// Преобразует выбранный локальный диапазон в доменную находку.
    /// </summary>
    private static Finding CreateFinding(BatchFinding candidate)
    {
        if (TextRange.TryCreate(
                candidate.Start,
                candidate.Length,
                out TextRange range,
                out _) &&
            Finding.TryCreate(
                range,
                candidate.Category,
                out Finding finding,
                out _))
        {
            return finding;
        }

        throw new InvalidDataException("Сохранённая находка повреждена.");
    }

    /// <summary>
    /// Отображает счётчик обработки в диапазон конкретного этапа.
    /// </summary>
    private static int Percentage(
        long processed,
        long total,
        int start,
        int width)
    {
        long bounded = Math.Clamp(
            processed,
            0,
            Math.Max(1, total));

        return start + (int)(bounded * width / Math.Max(1, total));
    }

    /// <summary>
    /// Формирует безопасный отказ после потери рабочей аренды.
    /// </summary>
    private static OperationError LostLease()
    {
        return WorkflowErrors.Conflict("anonymization.version_conflict");
    }

    /// <summary>
    /// Формирует безопасный отказ расхождения фактического результата с ожидаемыми заменами.
    /// </summary>
    private static OperationError IncompleteExport()
    {
        return WorkflowErrors.Input("anonymization.incomplete_export");
    }

    /// <summary>
    /// Останавливает callback потокового адаптера после сохранения типизированной причины отказа.
    /// </summary>
    private static InvalidDataException ReadInterrupted()
    {
        return new InvalidDataException("Проверка выходного документа прервана.");
    }

    /// <summary>
    /// Хеширует точный порядок и содержимое сегментов без сохранения их полного текста.
    /// </summary>
    private sealed class SegmentDigest : IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        internal void Append(
            int index,
            string text)
        {
            Span<byte> header = stackalloc byte[8];

            BinaryPrimitives.WriteInt32LittleEndian(
                header,
                index);

            BinaryPrimitives.WriteInt32LittleEndian(
                header[sizeof(int)..],
                text.Length);

            _hash.AppendData(header);

            // Оба прохода одного рабочего этапа используют одинаковое представление UTF-16.
            _hash.AppendData(MemoryMarshal.AsBytes(text.AsSpan()));
        }

        internal byte[] Complete()
        {
            return _hash.GetHashAndReset();
        }

        public void Dispose()
        {
            _hash.Dispose();
        }
    }

    /// <summary>
    /// Содержит один сегмент и его проверенный набор выбранных находок.
    /// </summary>
    private sealed record ExportSegment(
        WorkflowSegment Segment,
        Finding[] Selected);

    /// <summary>
    /// Точный диапазон кандидата, сознательно оставленного пользователем.
    /// </summary>
    private readonly record struct ResidualRange(
        int Start,
        int Length,
        EntityCategory Category);

    /// <summary>
    /// Счётчик и контрольная сумма всех ожидаемых восстановленных фрагментов.
    /// </summary>
    private sealed record RestorePreparation(
        long SegmentCount,
        byte[] Digest);
}

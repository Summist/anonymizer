using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Формирует и проверяет большие выходные документы без загрузки целого файла или каталога в память.
/// </summary>
/// <remarks>
/// Подготовка, запись, повторная проверка и антивирусное сканирование выполняются до передачи артефакта на
/// публикацию. Незавершённый или не прошедший проверку артефакт остаётся недоступным для скачивания и
/// подлежит очистке.
/// </remarks>
public sealed class LargeWorkflowWriter
{
    /// <summary>
    /// Порог количества сегментов для сброса группы предварительной загрузки маркеров.
    /// </summary>
    private const int MaximumPrefetchSegments = 512;
    /// <summary>
    /// Порог суммарной длины текста сегментов в группе предварительной загрузки маркеров.
    /// </summary>
    private const int MaximumPrefetchCharacters = 1_000_000;
    /// <summary>
    /// Порог количества выбранных находок для сброса группы экспорта.
    /// </summary>
    private const int MaximumPrefetchFindings = 512;

    /// <summary>
    /// Хранилище исходных и ещё не опубликованных выходных артефактов.
    /// </summary>
    private readonly IWorkflowArtifactStore _artifacts;
    /// <summary>
    /// Хранилище опубликованных результатов анализа и порций замен текущей аренды.
    /// </summary>
    private readonly IWorkflowBatchStore _batches;
    /// <summary>
    /// Адаптер потокового разбора и записи поддерживаемых форматов документов.
    /// </summary>
    private readonly IStreamingDocumentAdapter _documents;
    /// <summary>
    /// Средство обязательного сканирования входных и выходных файлов на вредоносное содержимое.
    /// </summary>
    private readonly IWorkflowMalwareScanner _scanner;
    /// <summary>
    /// Каталог маркеров с проверкой владельца, поколения и подлинности исходных значений.
    /// </summary>
    private readonly IWorkflowMarkerCatalog _markerCatalog;
    /// <summary>
    /// Обработчик повторного поиска чувствительных данных в видимых областях экспортируемого текста.
    /// </summary>
    private readonly TextScanner _textScanner;

    /// <summary>
    /// Создаёт координатор потокового экспорта и восстановления документов.
    /// </summary>
    /// <param name="artifacts">Хранилище приватных файлов.</param>
    /// <param name="batches">Хранилище порций обработки и анализа.</param>
    /// <param name="documents">Адаптер потокового чтения и записи документов.</param>
    /// <param name="scanner">Антивирусный сканер.</param>
    /// <param name="markerCatalog">Каталог маркеров.</param>
    /// <param name="detectors">Детекторы чувствительных данных для проверки остаточных находок.</param>
    /// <exception cref="ArgumentNullException">Не передана одна из обязательных зависимостей.</exception>
    /// <remarks>
    /// Все зависимости обязательны. Повторный поиск использует те же детекторы, что и первичный анализ.
    /// </remarks>
    public LargeWorkflowWriter(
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
        _textScanner = new TextScanner(detectors);
    }

    /// <summary>
    /// Фиксирует выбранные замены, проверяет выходной файл и возвращает ссылку для атомарной публикации.
    /// </summary>
    /// <param name="manifest">Манифест задания, содержащий ссылки на поколения данных и параметры документа.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Итог готового экспорта, необходимость повторного ревью либо ожидаемая ошибка обработки.</returns>
    /// <remarks>
    /// Артефакт публикуется только вызывающим сценарием после проверки каждого маркера, остаточных данных и
    /// антивируса. Если найдены новые требующие ревью диапазоны, файл не становится доступным для скачивания.
    /// </remarks>
    public async Task<Result<LargeWorkflowOutcome, OperationError>> ExportAsync(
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

            if (manifest.ResidualIssues.Count > 0)
            {
                // Новые видимые диапазоны предъявляются пользователю до новой выгрузки.
                // Артефакт этого прохода не становится доступным для скачивания.
                return new LargeWorkflowOutcome(
                    WorkflowStage.NeedsReview,
                    manifest.Serialize(),
                    "anonymization.residual_review_required");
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
    /// Проверяет маркеры загруженного ответа, восстанавливает значения и сверяет итоговый файл.
    /// </summary>
    /// <param name="manifest">Манифест задания, содержащий ссылки на поколения данных и параметры документа.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Итог восстановления для публикации либо ожидаемая ошибка обработки.</returns>
    /// <remarks>
    /// Используется только опубликованное поколение каталога. До записи проверяются маркеры всего входного
    /// файла и антивирус; после записи повторно сверяется содержимое и выполняется антивирусная проверка.
    /// </remarks>
    public async Task<Result<LargeWorkflowOutcome, OperationError>> RestoreAsync(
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
    /// <param name="manifest">Манифест задания, содержащий ссылки на поколения данных и параметры документа.</param>
    /// <param name="review">Читатель исходных сегментов и зафиксированного пользователем выбора.</param>
    /// <param name="replacements">Порции замен, принадлежащие текущему рабочему поколению задания.</param>
    /// <param name="markerEngine">Движок маркеров, связанный с владельцем, заданием и поколением каталога.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка выбора, формирования маркеров или записи порций либо null при успехе.</returns>
    /// <remarks>
    /// Проверяет непересечение выбранных диапазонов, загружает маркеры ограниченными группами и сверяет общее
    /// число замен с зафиксированным числом выбранных находок.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка открытия или антивирусной проверки либо null после проверки всего файла.</returns>
    /// <remarks>
    /// Требует поток с поддержкой чтения и позиционирования. Проверка не считается успешной, если сканер не
    /// подтвердил чистоту файла либо не прочитал его до конца.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="sourceId">Идентификатор исходного артефакта.</param>
    /// <param name="extension">Расширение, определяющее формат документа.</param>
    /// <param name="outputId">Идентификатор незавершённого выходного артефакта.</param>
    /// <param name="replacements">Порции замен, принадлежащие текущему рабочему поколению задания.</param>
    /// <param name="segmentCount">Ожидаемое количество сегментов документа.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="startPercentage">Начальная граница процента фазы записи.</param>
    /// <param name="endPercentage">Конечная граница процента фазы записи.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Завершённый выходной артефакт или ошибка потоковой записи и проверки.</returns>
    /// <remarks>
    /// Запись останавливается при потере аренды. Выходной артефакт завершает запись только после совпадения
    /// количества сегментов и применённых замен; это ещё не означает публикацию результата задания.
    /// </remarks>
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
        await using IWorkflowArtifactWriteSession destination = _artifacts.OpenWrite(ownerId, outputId);

        bool leaseLost = false;

        Result<DocumentWriteSummary, OperationError> written = await _documents.RewriteAsync(
            source,
            extension,
            destination.Stream,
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
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    /// <param name="manifest">Манифест задания, содержащий ссылки на поколения данных и параметры документа.</param>
    /// <param name="review">Читатель исходных сегментов и зафиксированного пользователем выбора.</param>
    /// <param name="replacements">Порции замен, принадлежащие текущему рабочему поколению задания.</param>
    /// <param name="markerEngine">Движок маркеров, связанный с владельцем, заданием и поколением каталога.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка проверки либо null; в манифесте сохраняются найденные остаточные диапазоны.</returns>
    /// <remarks>
    /// Восстановление проверяемого текста должно точно совпасть с исходным сегментом. Преднамеренно
    /// оставленные пользователем категории не предъявляются повторно; новые остаточные диапазоны
    /// ограничиваются 256 записями.
    /// </remarks>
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

        var cache = new WorkflowScanResultCache(_textScanner, manifest.AnalysisOptions);
        var planner = new ResidualCandidatePlanner(cache);

        OperationError? verificationError = null;
        long processed = 0;
        long markerCount = 0;

        var issues = new List<ResidualIssue>();
        bool truncated = false;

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

                Result<IReadOnlyList<FindingDto>, OperationError> residual = await CheckResidualAsync(
                    original,
                    matches,
                    planner,
                    cancellationToken).ConfigureAwait(false);

                if (residual.Value is OperationError residualError)
                {
                    verificationError = residualError;

                    throw ReadInterrupted();
                }

                foreach (FindingDto issue in (IReadOnlyList<FindingDto>)residual.Value)
                {
                    // Полностью отключённая категория означает явное решение пользователя
                    // оставить её данные. Не меняем этот выбор при повторном поиске.
                    if (!manifest.IsCategorySelected(issue.Category))
                    {
                        continue;
                    }

                    if (issues.Count < 256)
                    {
                        issues.Add(new ResidualIssue(
                            segment.Index,
                            (int)issue.Start,
                            (int)issue.Length,
                            issue.Category));
                    }
                    else
                    {
                        truncated = true;
                    }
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

        manifest.ResidualIssues = issues;
        manifest.ResidualIssuesTruncated = truncated;

        return null;
    }

    /// <summary>
    /// Читает ограниченную группу сегментов и объединяет запросы их маркеров перед проверкой.
    /// </summary>
    /// <param name="source">Поток проверяемого документа.</param>
    /// <param name="extension">Расширение, определяющее формат документа.</param>
    /// <param name="markerEngine">Движок маркеров, связанный с владельцем, заданием и поколением каталога.</param>
    /// <param name="publishedOnly">Признак разрешения чтения только опубликованного каталога маркеров.</param>
    /// <param name="process">Асинхронный обработчик каждого сегмента после предварительной загрузки его маркеров.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Сводка разбора документа либо ожидаемая ошибка чтения или предварительной загрузки.</returns>
    /// <remarks>
    /// Сохраняет порядок сегментов и не передаёт группу обработчику при ошибке предварительной загрузки.
    /// Исключение некорректного содержимого преобразуется в безопасную причину отказа.
    /// </remarks>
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
    /// Проверяет выбранные позиции и остаточные данные в тех же координатах, что использовались до ревью.
    /// </summary>
    /// <param name="original">Исходный сегмент документа и его зафиксированный выбор.</param>
    /// <param name="markers">Фактически проверенные замены выбранных находок.</param>
    /// <param name="planner">Повторный поиск с настройками текущего задания.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Список неожиданных остаточных находок либо ошибка несовпадения координат или повторного поиска.</returns>
    /// <remarks>
    /// Сравнивает координаты маркеров с выбранными диапазонами. Повторный анализ получает канонически
    /// замаскированный исходный текст, а не технические символы маркеров.
    /// </remarks>
    private static Task<Result<IReadOnlyList<FindingDto>, OperationError>> CheckResidualAsync(
        ReviewedWorkflowSegment original,
        List<MarkerExportMatch> markers,
        ResidualCandidatePlanner planner,
        CancellationToken token)
    {
        FindingDto[] selected = original.Findings
            .Where(item => item.Selected)
            .Select(item => new FindingDto(
                item.Finding.Start,
                item.Finding.Length,
                item.Finding.Category))
            .OrderBy(item => item.Start)
            .ToArray();

        if (markers.Count != selected.Length)
        {
            return Task.FromResult<Result<IReadOnlyList<FindingDto>, OperationError>>(IncompleteExport());
        }

        for (int index = 0; index < markers.Count; index++)
        {
            if (markers[index].Start != selected[index].Start ||
                markers[index].Length != selected[index].Length)
            {
                return Task.FromResult<Result<IReadOnlyList<FindingDto>, OperationError>>(IncompleteExport());
            }
        }

        FindingDto[] rejected = original.Findings
            .Where(item => !item.Selected)
            .Select(item => new FindingDto(
                item.Finding.Start,
                item.Finding.Length,
                item.Finding.Category))
            .ToArray();

        // Фактический результат уже проверен посегментно: подлинные маркеры
        // восстановили ровно оригинал. Поэтому сканируем неизменившиеся видимые
        // части в канонической маске и не передаём детекторам символы маркеров.
        return planner.FindUnexpectedAsync(
            original.Segment.Text,
            selected,
            rejected,
            token);
    }

    /// <summary>
    /// Проверяет маркеры всего входного файла и сохраняет ограниченные порции локальных восстановлений.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    /// <param name="extension">Расширение, определяющее формат документа.</param>
    /// <param name="replacements">Порции замен, принадлежащие текущему рабочему поколению задания.</param>
    /// <param name="markerEngine">Движок маркеров, связанный с владельцем, заданием и поколением каталога.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Количество и контрольная сумма ожидаемых восстановленных сегментов либо ошибка подготовки.</returns>
    /// <remarks>
    /// Обращается только к опубликованным маркерам и отклоняет файл без маркеров. Хеш ожидаемого содержимого
    /// вычисляется с учётом допустимой защиты CSV от формул.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    /// <param name="extension">Расширение, определяющее формат документа.</param>
    /// <param name="expected">Количество и контрольная сумма сегментов, рассчитанные до записи.</param>
    /// <param name="progress">Прогресс задания с актуальным снимком и контролем действующей аренды.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка при несовпадении сегментов, чтении или потере аренды; null при успехе.</returns>
    /// <remarks>
    /// Повторная проверка использует точный порядок сегментов и сравнивает контрольные суммы в постоянном
    /// времени, не удерживая содержимое всего документа.
    /// </remarks>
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
    /// <param name="source">Исходный текст сегмента.</param>
    /// <param name="replacements">Маркеры с локальными непересекающимися диапазонами, упорядоченными по началу.</param>
    /// <returns>Текст сегмента после подстановки маркеров.</returns>
    /// <exception cref="InvalidDataException">Координаты сохранённых замен некорректны либо результат превышает допустимую длину.</exception>
    /// <remarks>
    /// Проверяет валидность диапазонов и ограничение длины сегмента после замены.
    /// </remarks>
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
    /// <param name="text">Ожидаемый текст выходного сегмента.</param>
    /// <param name="extension">Расширение, определяющее формат документа.</param>
    /// <returns>Текст с защитным апострофом для опасного начала ячейки CSV либо исходный текст.</returns>
    /// <remarks>
    /// Для остальных форматов и безопасных значений преобразование отсутствует.
    /// </remarks>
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
    /// <param name="ownerId">Идентификатор владельца приватного артефакта.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    /// <returns>Задача ограниченной по времени очистки.</returns>
    /// <remarks>
    /// Использует собственный короткий срок на удаление. Если очистка невозможна из-за ожидаемой технической
    /// ошибки, артефакт остаётся неопубликованным для фоновой очистки.
    /// </remarks>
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
    /// <param name="candidate">Сохранённый кандидат из результатов анализа.</param>
    /// <returns>Доменная находка с проверенным диапазоном и категорией.</returns>
    /// <exception cref="InvalidDataException">Сохранённая находка нарушает доменные ограничения.</exception>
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
    /// <param name="processed">Количество обработанных элементов.</param>
    /// <param name="total">Общее количество элементов этапа.</param>
    /// <param name="start">Начальная граница процента.</param>
    /// <param name="width">Ширина диапазона процентов этапа.</param>
    /// <returns>Целочисленный процент этапа с ограничением обработанного количества.</returns>
    /// <remarks>
    /// Знаменатель не меньше единицы; отрицательный или превышающий объём счётчик ограничивается диапазоном
    /// перед вычислением.
    /// </remarks>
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
    /// <returns>Ошибка конфликта версии задания.</returns>
    private static OperationError LostLease()
    {
        return WorkflowErrors.Conflict("anonymization.version_conflict");
    }

    /// <summary>
    /// Формирует безопасный отказ расхождения фактического результата с ожидаемыми заменами.
    /// </summary>
    /// <returns>Ошибка неполного или несогласованного экспорта без исходных данных.</returns>
    private static OperationError IncompleteExport()
    {
        return WorkflowErrors.Input("anonymization.incomplete_export");
    }

    /// <summary>
    /// Останавливает callback потокового адаптера после сохранения типизированной причины отказа.
    /// </summary>
    /// <returns>Исключение прерывания проверки без чувствительных данных.</returns>
    /// <remarks>
    /// Используется для прерывания callback; ожидаемая прикладная причина отказа сохраняется отдельно.
    /// </remarks>
    private static InvalidDataException ReadInterrupted()
    {
        return new InvalidDataException("Проверка выходного документа прервана.");
    }

    /// <summary>
    /// Хеширует точный порядок и содержимое сегментов без сохранения их полного текста.
    /// </summary>
    /// <remarks>
    /// Перед каждым текстом добавляет номер и длину сегмента, что сохраняет однозначность границ. Оба прохода
    /// одного рабочего этапа используют одинаковое представление UTF-16.
    /// </remarks>
    private sealed class SegmentDigest : IDisposable
    {
        /// <summary>
        /// Инкрементальное состояние SHA-256 для последовательности сегментов.
        /// </summary>
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        /// <summary>
        /// Добавляет к хешу номер, длину и содержимое очередного сегмента.
        /// </summary>
        /// <param name="index">Индекс сегмента в порядке документа.</param>
        /// <param name="text">Точное содержимое сегмента в UTF-16.</param>
        public void Append(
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

        /// <summary>
        /// Завершает вычисление контрольной суммы и сбрасывает инкрементальное состояние.
        /// </summary>
        /// <returns>Контрольная сумма SHA-256 всех ранее добавленных сегментов.</returns>
        public byte[] Complete()
        {
            return _hash.GetHashAndReset();
        }

        /// <summary>
        /// Освобождает ресурсы инкрементального хеширования.
        /// </summary>
        public void Dispose()
        {
            _hash.Dispose();
        }
    }

    /// <summary>
    /// Содержит один сегмент и его проверенный набор выбранных находок.
    /// </summary>
    /// <param name="Segment">Исходный текстовый сегмент документа.</param>
    /// <param name="Selected">Отобранные доменные находки в порядке локальных диапазонов.</param>
    private sealed record ExportSegment(
        WorkflowSegment Segment,
        Finding[] Selected);

    /// <summary>
    /// Содержит счётчик и контрольную сумму ожидаемых восстановленных фрагментов.
    /// </summary>
    /// <param name="SegmentCount">Ожидаемое количество сегментов.</param>
    /// <param name="Digest">Контрольная сумма последовательности ожидаемых сегментов.</param>
    private sealed record RestorePreparation(
        long SegmentCount,
        byte[] Digest);
}

using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Workflow.Services;

/// <summary>
/// Предоставляет постраничное ревью больших заданий, управление выбором и доступ к завершённым артефактам.
/// </summary>
/// <remarks>
/// Для небольших заданий поддерживается чтение метаданных через прежний сценарий. Изменения большого ревью сохраняются по ожидаемой версии и не переписывают опубликованные автоматические находки.
/// </remarks>
public sealed class LargeWorkflowReviewService : IWorkflowReviewService
{
    /// <summary>
    /// Максимальное число ручных находок, хранящихся в манифесте одного задания.
    /// </summary>
    private const int MaximumManualFindings = 256;

    /// <summary>
    /// Хранилище заданий для чтения метаданных, сохранения манифеста и постановки экспорта в очередь.
    /// </summary>
    private readonly IWorkflowJobStore _jobs;

    /// <summary>
    /// Хранилище порций сегментов, автоматических находок и индивидуальных изменений выбора.
    /// </summary>
    private readonly IWorkflowBatchStore _batches;

    /// <summary>
    /// Хранилище завершённых приватных артефактов для скачивания владельцем.
    /// </summary>
    private readonly IWorkflowArtifactStore _artifacts;

    /// <summary>
    /// Сервис прежнего формата заданий для получения совместимых метаданных и состояния ревью.
    /// </summary>
    private readonly IAnonymizationWorkflowService _legacy;

    /// <summary>
    /// Создаёт сервис ревью с хранилищами заданий, порций, артефактов и прежним сценарием.
    /// </summary>
    /// <param name="jobs">Хранилище заданий.</param>
    /// <param name="batches">Хранилище порций и выбора.</param>
    /// <param name="artifacts">Хранилище файловых артефактов.</param>
    /// <param name="legacy">Сервис прежнего формата задания.</param>
    /// <exception cref="ArgumentNullException">Не задана одна из обязательных зависимостей.</exception>
    public LargeWorkflowReviewService(
        IWorkflowJobStore jobs,
        IWorkflowBatchStore batches,
        IWorkflowArtifactStore artifacts,
        IAnonymizationWorkflowService legacy)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(legacy);

        _jobs = jobs;
        _batches = batches;
        _artifacts = artifacts;
        _legacy = legacy;
    }

    /// <summary>
    /// Возвращает метаданные задания владельца без чтения порций большого документа.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Метаданные задания либо ожидаемый отказ при его отсутствии или ошибке прежнего сценария.</returns>
    /// <remarks>
    /// Для малого задания состояние ревью вычисляется по сохранённому списку находок, для большого — по манифесту.
    /// </remarks>
    public async Task<Result<WorkflowJobMetadata, OperationError>> GetMetadataAsync(
        Guid ownerId,
        Guid jobId,
        CancellationToken token)
    {
        WorkflowJob? job = await _jobs.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

        if (job is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (!LargeWorkflowManifest.IsLarge(job.Payload))
        {
            Result<WorkflowJobDetail, OperationError> legacy = await _legacy.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

            if (legacy.Value is OperationError error)
            {
                return error;
            }

            var detail = (WorkflowJobDetail)legacy.Value;

            return new WorkflowJobMetadata(
                detail.Summary,
                detail.FileName,
                detail.HasExport,
                detail.HasRestore,
                detail.CanRestore,
                detail.RestoreCount,
                false,
                BuildLegacyReview(detail));
        }

        var manifest = LargeWorkflowManifest.Read(job.Payload);

        return new WorkflowJobMetadata(
            WorkflowPayload.Summarize(job),
            manifest.FileName,
            manifest.ExportId is not null,
            manifest.RestoreIds.Count > 0,
            manifest.ExportId is not null && manifest.SelectedCount > 0 && manifest.RestoreIds.Count < 3,
            manifest.RestoreIds.Count,
            true,
            manifest.AnalysisSetId is null ? null : manifest.Review(job.Version),
            manifest.ResidualReviewAddedCount,
            manifest.ResidualIssuesTruncated,
            manifest.ResidualReviewStartId);
    }

    /// <summary>
    /// Вычисляет состояние ревью прежнего формата для отображения в общем интерфейсе.
    /// </summary>
    /// <param name="detail">Полное состояние задания прежнего формата.</param>
    /// <returns>Состояние ревью либо null, если сегментов ещё нет.</returns>
    /// <remarks>
    /// При отсутствии сохранённого выбора строится непересекающийся набор: предпочтение получают более ранние и длинные совпадения. Точные дубликаты объединяются при подсчёте кандидатов.
    /// </remarks>
    private static WorkflowReviewState? BuildLegacyReview(WorkflowJobDetail detail)
    {
        if (detail.Segments.Count == 0)
        {
            return null;
        }

        IReadOnlyList<WorkflowSelection> selected;

        if (detail.Selections is not null)
        {
            selected = detail.Selections;
        }
        else
        {
            var defaults = new List<WorkflowSelection>();

            foreach (IGrouping<int, WorkflowSelection> group in detail.Findings.GroupBy(finding => finding.SegmentIndex))
            {
                int end = 0;

                foreach (WorkflowSelection finding in group.OrderBy(item => item.Start)
                             .ThenByDescending(item => item.Length)
                             .ThenBy(item => item.Category))
                {
                    if (finding.Start < end)
                    {
                        continue;
                    }

                    defaults.Add(finding);
                    end = checked(finding.Start + finding.Length);
                }
            }

            selected = defaults;
        }

        WorkflowSelection[] candidates = detail.Findings.Concat(selected).Distinct().ToArray();

        var detected = candidates.GroupBy(item => item.Category)
            .ToDictionary(group => group.Key, group => group.LongCount());

        var accepted = selected.GroupBy(item => item.Category)
            .ToDictionary(group => group.Key, group => group.LongCount());

        return new WorkflowReviewState(
            0,
            detail.Summary.Version,
            candidates.LongLength,
            selected.Count,
            "custom",
            detail.Segments.Count,
            null,
            detected,
            accepted);
    }

    /// <summary>
    /// Возвращает ограниченную страницу кандидатов с состоянием выбора и контекстом текста.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="filter">Фильтры категории, сегмента и выбора, курсор, ревизия и размер страницы.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Страница находок и состояние ревью либо ожидаемый отказ.</returns>
    /// <remarks>
    /// За один вызов просматривается не более 16 384 кандидатов; курсор может продолжать поиск даже после пустой страницы. Перед возвратом прочитанной страницы сверяется версия задания.
    /// </remarks>
    public async Task<Result<WorkflowReviewPage, OperationError>> GetFindingsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewFilter filter,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, filter.Revision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;
        var items = new List<WorkflowReviewItem>();
        long total = filter.SegmentIndex is long filterSegment
            ? await CountSegmentAsync(context, filter, filterSegment, token).ConfigureAwait(false)
            : FilterCount(context.Manifest, filter);

        if (total == 0 || filter.Cursor == long.MaxValue)
        {
            return new WorkflowReviewPage(items, null, total, context.Manifest.Review(context.Job.Version));
        }

        long start = (filter.Cursor ?? -1) + 1;

        if (filter.SegmentIndex is long segmentIndex && start < context.Manifest.CandidateCount)
        {
            start = Math.Max(start, await FindSegmentStartAsync(context, segmentIndex, token).ConfigureAwait(false));
        }

        long? next = null;
        int scanned = 0;

        await foreach (Candidate candidate in EnumerateAsync(context, start, token, filter.SegmentIndex).ConfigureAwait(false))
        {
            BatchFinding finding = candidate.Finding;

            if (++scanned > 16_384)
            {
                next = finding.Id - 1;
                break;
            }

            bool selected = BatchWorkflowRecords.IsSelected(context.Manifest, finding, candidate.Overrides);

            if (filter.SegmentIndex is long wantedSegment && finding.SegmentIndex != wantedSegment ||
                filter.Category is EntityCategory category && finding.Category != category ||
                filter.Filter == "selected" && !selected || filter.Filter == "unselected" && selected)
            {
                continue;
            }

            if (items.Count >= filter.Limit)
            {
                next = items[^1].Id;
                break;
            }

            WorkflowSegment? segment = await ReadSegmentAsync(context, finding.SegmentIndex, token).ConfigureAwait(false);

            if (segment is null)
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            bool overlaps = !selected && await OverlapsInPageAsync(context, candidate, token).ConfigureAwait(false);

            items.Add(ToItem(context.Manifest, finding, candidate.Overrides, segment.Text) with
            {
                OverlapsSelected = overlaps
            });
        }

        WorkflowJob? current = await _jobs.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

        if (current?.Version != context.Job.Version)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        return new WorkflowReviewPage(items, next, total, context.Manifest.Review(context.Job.Version));
    }

    /// <summary>
    /// Возвращает страницу индексов и длин сегментов в исходной последовательности.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="query">Ревизия, курсор и максимальный размер страницы.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Страница метаданных сегментов либо ожидаемый отказ.</returns>
    public async Task<Result<WorkflowReviewSegmentPage, OperationError>> GetSegmentsAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSegmentQuery query,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, query.Revision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;
        long cursor = query.Cursor == long.MaxValue ? long.MaxValue : (query.Cursor ?? -1) + 1;
        var items = new List<WorkflowReviewSegmentInfo>();

        while (cursor < context.Manifest.SegmentCount && items.Count < query.Limit)
        {
            WorkflowBatch? batch = await _batches.ReadContainingAsync(
                ownerId, jobId, context.SetId, WorkflowBatchKind.Segments, cursor, token).ConfigureAwait(false);

            if (batch is null)
            {
                return WorkflowErrors.Input("anonymization.processing_failed");
            }

            foreach (WorkflowSegment segment in BatchWorkflowRecords.Deserialize<WorkflowSegment[]>(batch.Payload))
            {
                if (segment.Index < cursor)
                {
                    continue;
                }

                items.Add(new WorkflowReviewSegmentInfo(segment.Index, segment.Text.Length));
                cursor = (long)segment.Index + 1;

                if (items.Count == query.Limit)
                {
                    break;
                }
            }
        }

        return new WorkflowReviewSegmentPage(
            items,
            cursor < context.Manifest.SegmentCount ? cursor - 1 : null,
            context.Manifest.SegmentCount,
            context.Manifest.Review(context.Job.Version));
    }

    /// <summary>
    /// Возвращает запрошенное окно текста сегмента без разрезания суррогатных пар.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="query">Ревизия, индекс сегмента, смещение и длина окна.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Текстовое окно с фактическим началом и полной длиной сегмента либо ожидаемый отказ.</returns>
    /// <remarks>
    /// При попадании границы окна внутрь суррогатной пары соответствующая граница сдвигается на одну позицию влево.
    /// </remarks>
    public async Task<Result<WorkflowReviewText, OperationError>> GetTextAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewTextQuery query,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, query.Revision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;
        WorkflowSegment? segment = await ReadSegmentAsync(context, query.SegmentIndex, token).ConfigureAwait(false);

        if (segment is null || query.Start > segment.Text.Length || query.Start < 0 || query.Length <= 0)
        {
            return WorkflowErrors.NotFound();
        }

        int start = (int)query.Start;
        int end = Math.Min(segment.Text.Length, start + query.Length);

        if (!IsBoundary(segment.Text, start))
        {
            start--;
        }

        if (!IsBoundary(segment.Text, end))
        {
            end--;
        }

        return new WorkflowReviewText(segment.Index, start, segment.Text[start..end], segment.Text.Length);
    }

    /// <summary>
    /// Применяет режим, выбор категории или изменение одного кандидата по актуальной версии.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="command">Команда изменения выбора с идентификатором запроса, ревизией и версией.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Обновлённое состояние ревью либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Повтор последнего идентичного запроса возвращает сохранённое состояние. Смена режима сбрасывает индивидуальные изменения, а выбранные диапазоны не должны пересекаться.
    /// </remarks>
    public async Task<Result<WorkflowReviewState, OperationError>> ApplySelectionAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowReviewSelectionCommand command,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, command.Revision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;
        LargeWorkflowManifest manifest = context.Manifest;

        string commandHash = HashCommand(command);

        if (manifest.LastRequestId == command.RequestId)
        {
            return manifest.LastRequestHash == commandHash
                ? manifest.Review(context.Job.Version)
                : WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        if (!CanEdit(context, command.Version))
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        manifest.LastRequestId = command.RequestId;
        manifest.LastRequestHash = commandHash;

        if (command.Mode is string mode)
        {
            if (mode is not ("all" or "none"))
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            manifest.Mode = mode;
            manifest.CategorySelection.Clear();
            ResetOverrides(manifest);

            return await SaveManifestAsync(context, token).ConfigureAwait(false);
        }

        if (command.Category is EntityCategory category && command.CategorySelected is bool categorySelected)
        {
            manifest.CategorySelection[category] = categorySelected;

            // Новый режим категории создаёт согласованный непересекающийся базовый набор.
            ResetOverrides(manifest);

            return await SaveManifestAsync(context, token).ConfigureAwait(false);
        }

        if (command.Changes is not { Count: 1 } changes)
        {
            return WorkflowErrors.Input("anonymization.invalid_selection");
        }

        WorkflowBatch? target = null;
        BatchReviewOverrides? overrides = null;

        foreach (WorkflowSelectionChange change in changes)
        {
            Candidate? candidate = await ReadCandidateAsync(context, change.Id, token).ConfigureAwait(false);

            if (candidate is null)
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            bool manual = candidate.Batch is null;

            if (manual && target is not null || !manual && target is not null && candidate.Batch!.StartIndex != target.StartIndex)
            {
                return WorkflowErrors.Input("anonymization.invalid_selection");
            }

            if (!manual && target is null)
            {
                target = candidate.Batch;
                overrides = candidate.Overrides ?? new BatchReviewOverrides([]);
            }

            BatchFinding finding = candidate.Finding;
            BatchReviewOverrides? currentOverrides = manual ? null : overrides;
            bool previous = BatchWorkflowRecords.IsSelected(manifest, finding, currentOverrides);

            if (previous == change.Selected)
            {
                continue;
            }

            if (change.Selected && await HasOverlapAsync(context, finding, target, overrides, token).ConfigureAwait(false))
            {
                return WorkflowErrors.Input("anonymization.overlapping_selection");
            }

            var value = new BatchSelectionOverride(
                manifest.GetCategoryEpoch(finding.Category),
                change.Selected);

            if (manual)
            {
                manifest.ManualOverrides[finding.Id] = value;
            }
            else
            {
                overrides!.Changes[finding.Id] = value;
            }

            manifest.OverrideDeltas[finding.Category] =
                manifest.OverrideDeltas.GetValueOrDefault(finding.Category) + (change.Selected ? 1 : -1);
        }

        manifest.Recount();

        if (target is null)
        {
            return await SaveManifestAsync(context, token).ConfigureAwait(false);
        }

        Result<WorkflowJobSummary, OperationError> saved = await _batches.SaveReviewBatchAsync(
            ownerId,
            jobId,
            context.Job.Version,
            context.SetId,
            target.StartIndex,
            target.ItemCount,
            BatchWorkflowRecords.Serialize(overrides!),
            manifest.Serialize(),
            token).ConfigureAwait(false);

        if (saved.Value is OperationError saveError)
        {
            return saveError;
        }

        return manifest.Review(((WorkflowJobSummary)saved.Value).Version);
    }

    /// <summary>
    /// Добавляет вручную отмеченный диапазон без изменения опубликованных автоматических порций.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="command">Команда ручной находки с координатами, категорией, идентификатором запроса и версией.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Обновлённое состояние ревью и ручная находка либо ожидаемый отказ.</returns>
    /// <remarks>
    /// Проверяются границы UTF-16, версия и отсутствие пересечения с выбранными диапазонами. Ручные находки добавляются в манифест после автоматических и ограничены установленной квотой.
    /// </remarks>
    public async Task<Result<WorkflowManualReviewResult, OperationError>> AddManualAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowManualRangeCommand command,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, command.Revision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;
        LargeWorkflowManifest manifest = context.Manifest;
        WorkflowSegment? segment = await ReadSegmentAsync(context, command.SegmentIndex, token).ConfigureAwait(false);

        if (segment is null || command.Start < 0 || command.Length <= 0 || command.Start > segment.Text.Length - command.Length ||
            !IsBoundary(segment.Text, (int)command.Start) || !IsBoundary(segment.Text, checked((int)command.Start + command.Length)))
        {
            return WorkflowErrors.Input("anonymization.invalid_selection");
        }

        string commandHash = HashCommand(command);

        if (manifest.LastRequestId == command.RequestId)
        {
            if (manifest.LastRequestHash != commandHash || manifest.ManualFindings.LastOrDefault() is not BatchFinding previous)
            {
                return WorkflowErrors.Conflict("anonymization.version_conflict");
            }

            return new WorkflowManualReviewResult(manifest.Review(context.Job.Version), ToItem(manifest, previous, null, segment.Text));
        }

        if (!CanEdit(context, command.Version) || manifest.ManualFindings.Count >= MaximumManualFindings)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        var finding = new BatchFinding(
            manifest.CandidateCount + manifest.ManualFindings.Count,
            segment.Index,
            (int)command.Start,
            command.Length,
            command.Category,
            false);

        if (await HasOverlapAsync(context, finding, null, null, token).ConfigureAwait(false))
        {
            return WorkflowErrors.Input("anonymization.overlapping_selection");
        }

        manifest.ManualFindings.Add(finding);
        manifest.ManualOverrides[finding.Id] = new BatchSelectionOverride(
            manifest.GetCategoryEpoch(finding.Category),
            true);

        manifest.OverrideDeltas[finding.Category] = manifest.OverrideDeltas.GetValueOrDefault(finding.Category) + 1;
        manifest.LastRequestId = command.RequestId;
        manifest.LastRequestHash = commandHash;
        manifest.Recount();

        Result<WorkflowReviewState, OperationError> saved = await SaveManifestAsync(context, token).ConfigureAwait(false);

        if (saved.Value is OperationError saveError)
        {
            return saveError;
        }

        return new WorkflowManualReviewResult((WorkflowReviewState)saved.Value, ToItem(manifest, finding, null, segment.Text));
    }

    /// <summary>
    /// Ставит экспорт выбранных диапазонов в очередь по сохранённой версии ревью.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="request">Запрос с ревизией ревью, версией задания и версией выбора.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сводка задания в очереди экспорта либо ожидаемый отказ.</returns>
    public async Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
        Guid ownerId,
        Guid jobId,
        WorkflowLargeExportRequest request,
        CancellationToken token)
    {
        Result<ReviewContext, OperationError> found = await GetReviewAsync(ownerId, jobId, request.ReviewRevision, token).ConfigureAwait(false);

        if (found.Value is OperationError error)
        {
            return error;
        }

        var context = (ReviewContext)found.Value;

        if (!CanEdit(context, request.Version) || request.SelectionVersion != context.Job.Version)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        Result<WorkflowJob, OperationError> queued = await _jobs.TryUpdateAsync(
            context.Job,
            WorkflowStage.ExportQueued,
            0,
            context.Manifest.Serialize(),
            null,
            token).ConfigureAwait(false);

        return queued.Value is OperationError queueError ? queueError : WorkflowPayload.Summarize((WorkflowJob)queued.Value);
    }

    /// <summary>
    /// Открывает завершённый артефакт экспорта или последнего восстановления владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="kind">Вид скачивания: export или restored.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Имя файла, открытый поток, длина и идентификатор артефакта либо ожидаемый отказ.</returns>
    /// <remarks>
    /// При успешном открытии за освобождение переданного потока отвечает вызывающая сторона.
    /// </remarks>
    public async Task<Result<WorkflowArtifactDownload, OperationError>> OpenDownloadAsync(
        Guid ownerId,
        Guid jobId,
        string kind,
        CancellationToken token)
    {
        WorkflowJob? job = await _jobs.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

        if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return WorkflowErrors.NotFound();
        }

        var manifest = LargeWorkflowManifest.Read(job.Payload);

        Guid? id = kind switch
        {
            "export" => manifest.ExportId,
            "restored" => manifest.RestoreIds.Count > 0 ? manifest.RestoreIds[^1] : null,
            _ => null
        };

        if (id is not Guid artifactId)
        {
            return WorkflowErrors.NotFound();
        }

        Result<Stream, OperationError> opened = await _artifacts.OpenReadAsync(ownerId, artifactId, token).ConfigureAwait(false);

        if (opened.Value is OperationError error)
        {
            return error;
        }

        var stream = (Stream)opened.Value;
        string fileName = kind == "export"
            ? "anonymized" + manifest.Extension
            : "restored" + (manifest.LastRestoreExtension ?? manifest.Extension);

        return new WorkflowArtifactDownload(fileName, stream, stream.Length, artifactId.ToString("N"));
    }

    /// <summary>
    /// Загружает контекст опубликованного поколения ревью большого задания.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца задания.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="revision">Ожидаемая ревизия анализа либо null для любой актуальной ревизии.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Контекст задания, манифеста и поколения либо ожидаемый отказ.</returns>
    private async Task<Result<ReviewContext, OperationError>> GetReviewAsync(
        Guid ownerId,
        Guid jobId,
        long? revision,
        CancellationToken token)
    {
        WorkflowJob? job = await _jobs.GetAsync(ownerId, jobId, token).ConfigureAwait(false);

        if (job is null || !LargeWorkflowManifest.IsLarge(job.Payload))
        {
            return WorkflowErrors.NotFound();
        }

        var manifest = LargeWorkflowManifest.Read(job.Payload);

        if (manifest.AnalysisSetId is not Guid setId || revision is long expected && expected != manifest.Revision)
        {
            return WorkflowErrors.Conflict("anonymization.version_conflict");
        }

        return new ReviewContext(job, manifest, setId);
    }

    /// <summary>
    /// Читает сегмент по индексу с повторным использованием последней загруженной порции.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="segmentIndex">Индекс искомого сегмента.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Сегмент либо null для отсутствующего индекса или недоступной порции.</returns>
    private async Task<WorkflowSegment?> ReadSegmentAsync(
        ReviewContext context,
        long segmentIndex,
        CancellationToken token)
    {
        if (segmentIndex < 0 || segmentIndex >= context.Manifest.SegmentCount)
        {
            return null;
        }

        if (context.SegmentBatch is not WorkflowBatch cached ||
            segmentIndex < cached.StartIndex || segmentIndex >= cached.StartIndex + cached.ItemCount)
        {
            context.SegmentBatch = await _batches.ReadContainingAsync(
                context.Job.OwnerId, context.Job.Id, context.SetId, WorkflowBatchKind.Segments, segmentIndex, token).ConfigureAwait(false);

            context.SegmentItems = context.SegmentBatch is null ? [] :
                BatchWorkflowRecords.Deserialize<WorkflowSegment[]>(context.SegmentBatch.Payload);
        }

        return context.SegmentItems.FirstOrDefault(segment => segment.Index == segmentIndex);
    }

    /// <summary>
    /// Читает автоматическую или ручную находку и связанные данные индивидуального выбора.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="id">Стабильный идентификатор кандидата.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Кандидат с порцией и изменениями выбора либо null, если кандидат отсутствует.</returns>
    private async Task<Candidate?> ReadCandidateAsync(
        ReviewContext context,
        long id,
        CancellationToken token)
    {
        if (id >= context.Manifest.CandidateCount)
        {
            BatchFinding? manual = context.Manifest.ManualFindings.FirstOrDefault(finding => finding.Id == id);

            return manual is null ? null : new Candidate(manual, null, null);
        }

        if (id < 0)
        {
            return null;
        }

        WorkflowBatch? batch = await _batches.ReadContainingAsync(
            context.Job.OwnerId, context.Job.Id, context.SetId, WorkflowBatchKind.Findings, id, token).ConfigureAwait(false);

        if (batch is null)
        {
            return null;
        }

        BatchFinding? finding = BatchWorkflowRecords.Deserialize<BatchFinding[]>(batch.Payload).FirstOrDefault(item => item.Id == id);

        if (finding is null)
        {
            return null;
        }

        BatchReviewOverrides? overrides = await BatchWorkflowRecords.ReadOverridesAsync(
            _batches, context.Job.OwnerId, context.Job.Id, context.SetId, batch.StartIndex, token).ConfigureAwait(false);

        return new Candidate(finding, batch, overrides);
    }

    /// <summary>
    /// Перечисляет кандидатов от заданного идентификатора порциями, после чего проходит ручные находки.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="start">Наименьший включаемый идентификатор кандидата.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <param name="maximumSegmentIndex">Необязательная верхняя граница сегмента при обходе автоматических находок.</param>
    /// <returns>Асинхронная последовательность кандидатов с их порциями и изменениями выбора.</returns>
    /// <remarks>
    /// Верхняя граница сегмента применяется только к автоматическим находкам; вызывающий код отдельно фильтрует ручные находки.
    /// </remarks>
    /// <exception cref="InvalidDataException">Не удалось прочитать порцию автоматических находок.</exception>
    private async IAsyncEnumerable<Candidate> EnumerateAsync(
        ReviewContext context,
        long start,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token,
        long? maximumSegmentIndex = null)
    {
        long cursor = -1;
        bool passedSegment = false;

        if (start < context.Manifest.CandidateCount)
        {
            WorkflowBatch? first = await _batches.ReadContainingAsync(
                context.Job.OwnerId, context.Job.Id, context.SetId, WorkflowBatchKind.Findings, start, token).ConfigureAwait(false);

            if (first is not null)
            {
                cursor = first.StartIndex - 1;
            }

            while (!passedSegment)
            {
                Result<WorkflowBatchPage, OperationError> page = await _batches.ReadPageAsync(
                    context.Job.OwnerId, context.Job.Id, context.SetId, WorkflowBatchKind.Findings, cursor, 1, token).ConfigureAwait(false);

                if (page.Value is OperationError)
                {
                    throw new InvalidDataException("Порция результата недоступна.");
                }

                var result = (WorkflowBatchPage)page.Value;

                foreach (WorkflowBatch batch in result.Batches)
                {
                    BatchReviewOverrides? overrides = await BatchWorkflowRecords.ReadOverridesAsync(
                        _batches, context.Job.OwnerId, context.Job.Id, context.SetId, batch.StartIndex, token).ConfigureAwait(false);

                    BatchFinding[] batchItems = BatchWorkflowRecords.Deserialize<BatchFinding[]>(batch.Payload);

                    foreach (BatchFinding finding in batchItems)
                    {
                        if (maximumSegmentIndex is long maximum && finding.SegmentIndex > maximum)
                        {
                            passedSegment = true;
                            break;
                        }

                        if (finding.Id >= start)
                        {
                            yield return new Candidate(finding, batch, overrides, batchItems);
                        }
                    }
                }

                if (result.NextCursor is not long next || next <= cursor)
                {
                    break;
                }

                cursor = next;
            }
        }

        foreach (BatchFinding manual in context.Manifest.ManualFindings.Where(finding => finding.Id >= start))
        {
            yield return new Candidate(manual, null, null);
        }
    }

    /// <summary>
    /// Находит двоичным поиском первый автоматический идентификатор нужного или следующего сегмента.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="segmentIndex">Индекс сегмента, с которого требуется начать поиск.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Начальный идентификатор автоматической находки либо количество всех автоматических кандидатов.</returns>
    /// <remarks>
    /// Опирается на упорядоченность автоматических находок по сегментам.
    /// </remarks>
    /// <exception cref="InvalidDataException">Нарушена последовательность автоматических идентификаторов.</exception>
    private async Task<long> FindSegmentStartAsync(ReviewContext context, long segmentIndex, CancellationToken token)
    {
        long low = 0;
        long high = context.Manifest.CandidateCount;

        while (low < high)
        {
            long middle = low + (high - low) / 2;

            Candidate? candidate = await ReadCandidateAsync(context, middle, token).ConfigureAwait(false);

            if (candidate is null)
            {
                throw new InvalidDataException("Нарушена последовательность находок.");
            }

            if (candidate.Finding.SegmentIndex < segmentIndex)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>
    /// Подсчитывает кандидатов одного сегмента с учётом категории и актуального выбора.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="filter">Фильтр категории и состояния выбора.</param>
    /// <param name="segmentIndex">Индекс сегмента для подсчёта.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Количество подходящих автоматических и ручных кандидатов.</returns>
    private async Task<long> CountSegmentAsync(
        ReviewContext context,
        WorkflowReviewFilter filter,
        long segmentIndex,
        CancellationToken token)
    {
        long count = 0;
        long start = await FindSegmentStartAsync(context, segmentIndex, token).ConfigureAwait(false);

        await foreach (Candidate candidate in EnumerateAsync(context, start, token, segmentIndex).ConfigureAwait(false))
        {
            if (candidate.Finding.SegmentIndex != segmentIndex ||
                filter.Category is EntityCategory category && candidate.Finding.Category != category)
            {
                continue;
            }

            bool selected = BatchWorkflowRecords.IsSelected(context.Manifest, candidate.Finding, candidate.Overrides);

            if (filter.Filter == "selected" && !selected || filter.Filter == "unselected" && selected)
            {
                continue;
            }

            count++;
        }

        return count;
    }

    /// <summary>
    /// Определяет пересечение кандидата с выбранными диапазонами по порции и ручным находкам.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="candidate">Кандидат с данными загруженной порции.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>True, если найден пересекающийся выбранный диапазон.</returns>
    /// <remarks>
    /// Используется быстрый поиск в текущей порции. Если сегмент продолжается в соседней порции или данные порции отсутствуют, выполняется полный поиск пересечений.
    /// </remarks>
    private async Task<bool> OverlapsInPageAsync(
        ReviewContext context,
        Candidate candidate,
        CancellationToken token)
    {
        BatchFinding finding = candidate.Finding;

        if (candidate.BatchItems is not { Length: > 0 } items)
        {
            return await HasOverlapAsync(context, finding, null, null, token).ConfigureAwait(false);
        }

        bool overlaps = items.Any(other =>
            other.Id != finding.Id && other.SegmentIndex == finding.SegmentIndex &&
            other.Start < finding.Start + finding.Length && finding.Start < other.Start + other.Length &&
            BatchWorkflowRecords.IsSelected(context.Manifest, other, candidate.Overrides));

        if (overlaps)
        {
            return true;
        }

        // Обычно весь сегмент находится в одной порции. Проверяем соседнюю только на границе.
        if (items[0].SegmentIndex == finding.SegmentIndex && items[0].Id > 0)
        {
            Candidate? previous = await ReadCandidateAsync(context, items[0].Id - 1, token).ConfigureAwait(false);

            if (previous?.Finding.SegmentIndex == finding.SegmentIndex)
            {
                return await HasOverlapAsync(context, finding, null, null, token).ConfigureAwait(false);
            }
        }

        if (items[^1].SegmentIndex == finding.SegmentIndex && items[^1].Id + 1 < context.Manifest.CandidateCount)
        {
            Candidate? next = await ReadCandidateAsync(context, items[^1].Id + 1, token).ConfigureAwait(false);

            if (next?.Finding.SegmentIndex == finding.SegmentIndex)
            {
                return await HasOverlapAsync(context, finding, null, null, token).ConfigureAwait(false);
            }
        }

        return context.Manifest.ManualFindings.Any(other =>
            other.Id != finding.Id && other.SegmentIndex == finding.SegmentIndex &&
            other.Start < finding.Start + finding.Length && finding.Start < other.Start + other.Length &&
            BatchWorkflowRecords.IsSelected(context.Manifest, other, null));
    }

    /// <summary>
    /// Проверяет пересечение находки с выбранными диапазонами того же сегмента.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="finding">Находка, координаты и категорию которой необходимо проверить.</param>
    /// <param name="changedBatch">Порция, для которой имеются ещё не сохранённые изменения, либо null.</param>
    /// <param name="changedOverrides">Актуальные несохранённые изменения этой порции либо null.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>True, если другой выбранный диапазон пересекает находку.</returns>
    /// <remarks>
    /// Для изменяемой порции используется переданный выбор, а для остальных — сохранённый. Ручные находки проверяются отдельно.
    /// </remarks>
    private async Task<bool> HasOverlapAsync(
        ReviewContext context,
        BatchFinding finding,
        WorkflowBatch? changedBatch,
        BatchReviewOverrides? changedOverrides,
        CancellationToken token)
    {
        long start = await FindSegmentStartAsync(context, finding.SegmentIndex, token).ConfigureAwait(false);

        await foreach (Candidate candidate in EnumerateAsync(context, start, token).ConfigureAwait(false))
        {
            BatchFinding other = candidate.Finding;

            if (other.Id < context.Manifest.CandidateCount && other.SegmentIndex > finding.SegmentIndex)
            {
                break;
            }

            if (other.Id != finding.Id && other.SegmentIndex == finding.SegmentIndex &&
                other.Start < finding.Start + finding.Length && finding.Start < other.Start + other.Length)
            {
                BatchReviewOverrides? overrides = changedBatch is not null && candidate.Batch?.StartIndex == changedBatch.StartIndex
                    ? changedOverrides
                    : candidate.Overrides;

                if (BatchWorkflowRecords.IsSelected(context.Manifest, other, overrides))
                {
                    return true;
                }
            }
        }

        return context.Manifest.ManualFindings.Any(other =>
            other.Id != finding.Id && other.SegmentIndex == finding.SegmentIndex &&
            other.Start < finding.Start + finding.Length && finding.Start < other.Start + other.Length &&
            BatchWorkflowRecords.IsSelected(context.Manifest, other, null));
    }

    /// <summary>
    /// Сохраняет манифест по ожидаемой версии задания, не меняя этап и прогресс.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Состояние ревью с новой версией либо ожидаемый отказ.</returns>
    private async Task<Result<WorkflowReviewState, OperationError>> SaveManifestAsync(ReviewContext context, CancellationToken token)
    {
        Result<WorkflowJob, OperationError> result = await _jobs.TryUpdateAsync(
            context.Job,
            context.Job.Stage,
            context.Job.Progress,
            context.Manifest.Serialize(),
            null,
            token).ConfigureAwait(false);

        return result.Value is OperationError error ? error : context.Manifest.Review(((WorkflowJob)result.Value).Version);
    }

    /// <summary>
    /// Вычисляет отпечаток сериализованной команды для проверки повтора запроса.
    /// </summary>
    /// <typeparam name="T">Тип команды.</typeparam>
    /// <param name="command">Команда, содержимое которой необходимо сопоставить.</param>
    /// <returns>Шестнадцатеричное представление SHA-256 сериализованной команды.</returns>
    private static string HashCommand<T>(T command) =>
        Convert.ToHexString(SHA256.HashData(BatchWorkflowRecords.Serialize(command)));

    /// <summary>
    /// Начинает новую эпоху выбора и пересчитывает счётчики согласованного базового набора.
    /// </summary>
    /// <param name="manifest">Манифест большого задания.</param>
    /// <remarks>
    /// Сброс эпох категорий и накопленных изменений делает прежние индивидуальные изменения неактуальными; ручные находки как кандидаты сохраняются.
    /// </remarks>
    private static void ResetOverrides(LargeWorkflowManifest manifest)
    {
        manifest.PolicyEpoch++;
        manifest.CategoryEpoch.Clear();
        manifest.OverrideDeltas.Clear();
        manifest.ManualOverrides.Clear();
        manifest.Recount();
    }

    /// <summary>
    /// Проверяет совпадение версии задания и возможность изменения выбора на текущем этапе.
    /// </summary>
    /// <param name="context">Контекст текущего поколения анализа.</param>
    /// <param name="version">Ожидаемая версия задания.</param>
    /// <returns>True для актуальной версии на этапе Review или NeedsReview.</returns>
    private static bool CanEdit(ReviewContext context, long version) =>
        context.Job.Version == version && context.Job.Stage is WorkflowStage.Review or WorkflowStage.NeedsReview;

    /// <summary>
    /// Проверяет, что позиция не проходит между половинами суррогатной пары UTF-16.
    /// </summary>
    /// <param name="text">Исходный текст сегмента.</param>
    /// <param name="position">Проверяемая позиция в замкнутом диапазоне от нуля до длины текста.</param>
    /// <returns>True, если позиция является допустимой границей.</returns>
    private static bool IsBoundary(string text, int position) =>
        position == 0 || position == text.Length || !char.IsSurrogatePair(text[position - 1], text[position]);

    /// <summary>
    /// Преобразует находку в элемент ревью с ограниченным текстовым контекстом.
    /// </summary>
    /// <param name="manifest">Манифест большого задания.</param>
    /// <param name="finding">Находка, координаты и категорию которой необходимо проверить.</param>
    /// <param name="overrides">Индивидуальные изменения выбранных кандидатов порции либо null.</param>
    /// <param name="text">Полный текст сегмента находки.</param>
    /// <returns>Элемент ревью с состоянием выбора, координатами и началом контекстного окна.</returns>
    /// <remarks>
    /// Окно охватывает до первых 192 единиц UTF-16 находки и по 32 единицы контекста с обеих сторон этого фрагмента; границы корректируются для сохранения суррогатных пар.
    /// </remarks>
    private static WorkflowReviewItem ToItem(
        LargeWorkflowManifest manifest,
        BatchFinding finding,
        BatchReviewOverrides? overrides,
        string text)
    {
        int start = Math.Max(0, finding.Start - 32);
        int end = Math.Min(text.Length, finding.Start + Math.Min(finding.Length, 192) + 32);

        if (!IsBoundary(text, start))
        {
            start--;
        }

        if (!IsBoundary(text, end))
        {
            end--;
        }

        return new WorkflowReviewItem(
            finding.Id,
            finding.SegmentIndex,
            finding.Start,
            finding.Length,
            finding.Category,
            BatchWorkflowRecords.IsSelected(manifest, finding, overrides),
            false,
            text[start..end],
            start);
    }

    /// <summary>
    /// Возвращает общее число кандидатов по фильтру категории и состояния выбора.
    /// </summary>
    /// <param name="manifest">Манифест большого задания.</param>
    /// <param name="filter">Фильтр категории и выбора без ограничения сегмента.</param>
    /// <returns>Количество подходящих кандидатов по счётчикам манифеста.</returns>
    private static long FilterCount(LargeWorkflowManifest manifest, WorkflowReviewFilter filter)
    {
        long total = manifest.CandidateCount + manifest.ManualFindings.Count;

        if (filter.Category is EntityCategory category)
        {
            total = manifest.CandidateCountsByCategory.GetValueOrDefault(category) +
                manifest.ManualFindings.Count(finding => finding.Category == category);

            long selected = (manifest.IsCategorySelected(category) ? manifest.CategoryCounts.GetValueOrDefault(category) : 0)
                + manifest.OverrideDeltas.GetValueOrDefault(category);

            return filter.Filter switch
            {
                "selected" => selected,
                "unselected" => total - selected,
                _ => total
            };
        }

        return filter.Filter switch
        {
            "selected" => manifest.SelectedCount,
            "unselected" => total - manifest.SelectedCount,
            _ => total
        };
    }

    /// <summary>
    /// Содержит снимок задания и опубликованного поколения ревью, а также кеш прочитанной порции.
    /// </summary>
    /// <param name="Job">Снимок задания с текущей версией.</param>
    /// <param name="Manifest">Манифест задания.</param>
    /// <param name="SetId">Идентификатор набора порций анализа.</param>
    private sealed record ReviewContext(WorkflowJob Job, LargeWorkflowManifest Manifest, Guid SetId)
    {
        /// <summary>
        /// Последняя загруженная порция сегментов текущего поколения.
        /// </summary>
        public WorkflowBatch? SegmentBatch { get; set; }

        /// <summary>
        /// Декодированные сегменты последней загруженной порции.
        /// </summary>
        public WorkflowSegment[] SegmentItems { get; set; } = [];
    }

    /// <summary>
    /// Связывает находку с порцией, индивидуальным выбором и необязательным кешем элементов.
    /// </summary>
    /// <param name="Finding">Автоматическая или ручная находка.</param>
    /// <param name="Batch">Порция автоматических находок либо null для ручной находки.</param>
    /// <param name="Overrides">Индивидуальные изменения выбора порции либо null.</param>
    /// <param name="BatchItems">Уже декодированные элементы порции для проверки пересечений либо null.</param>
    private sealed record Candidate(BatchFinding Finding, WorkflowBatch? Batch, BatchReviewOverrides? Overrides, BatchFinding[]? BatchItems = null);
}

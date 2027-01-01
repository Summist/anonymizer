using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Предоставляет страницы ревью и хранит выбор на сервере независимо от размера документа.
/// </summary>
internal sealed class LargeWorkflowReviewService : IWorkflowReviewService
{
    private const int MaximumManualFindings = 256;
    private readonly IWorkflowJobStore _jobs;
    private readonly IWorkflowBatchStore _batches;
    private readonly IWorkflowArtifactStore _artifacts;
    private readonly IAnonymizationWorkflowService _legacy;

    internal LargeWorkflowReviewService(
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
    /// Возвращает статус без чтения порций документа.
    /// </summary>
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
    /// Извлекает счётчики старого ревью, в том числе сохранённый индивидуальный выбор.
    /// </summary>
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
    /// Выбирает ограниченную страницу кандидатов, декодируя порции по мере необходимости.
    /// </summary>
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
    /// Возвращает индексы и длины сегментов в исходной последовательности.
    /// </summary>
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
    /// Возвращает ограниченное окно текста без разрезания суррогатной пары.
    /// </summary>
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
    /// Применяет режим, категорию или изменения одной порции по актуальной версии.
    /// </summary>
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
    /// Добавляет вручную выбранный диапазон без изменения опубликованных автоматических батчей.
    /// </summary>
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
    /// Ставит экспорт выбранных диапазонов в очередь по сохранённой версии.
    /// </summary>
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
    /// Открывает только завершённый артефакт, доступный владельцу.
    /// </summary>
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

    private static string HashCommand<T>(T command) =>
        Convert.ToHexString(SHA256.HashData(BatchWorkflowRecords.Serialize(command)));

    private static void ResetOverrides(LargeWorkflowManifest manifest)
    {
        manifest.PolicyEpoch++;
        manifest.CategoryEpoch.Clear();
        manifest.OverrideDeltas.Clear();
        manifest.ManualOverrides.Clear();
        manifest.Recount();
    }

    private static bool CanEdit(ReviewContext context, long version) =>
        context.Job.Version == version && context.Job.Stage is WorkflowStage.Review or WorkflowStage.NeedsReview;

    private static bool IsBoundary(string text, int position) =>
        position == 0 || position == text.Length || !char.IsSurrogatePair(text[position - 1], text[position]);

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

    private sealed record ReviewContext(WorkflowJob Job, LargeWorkflowManifest Manifest, Guid SetId)
    {
        internal WorkflowBatch? SegmentBatch { get; set; }
        internal WorkflowSegment[] SegmentItems { get; set; } = [];
    }

    private sealed record Candidate(BatchFinding Finding, WorkflowBatch? Batch, BatchReviewOverrides? Overrides, BatchFinding[]? BatchItems = null);
}

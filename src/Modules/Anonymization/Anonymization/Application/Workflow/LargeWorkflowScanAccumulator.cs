using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Записывает сегменты и кандидатов одного рабочего поколения, не удерживая весь документ.
/// </summary>
internal sealed class LargeWorkflowScanAccumulator : IDisposable
{
    private readonly WorkflowStagedBatchWriter<WorkflowSegment> _segments;
    private readonly WorkflowStagedBatchWriter<BatchFinding> _findings;
    private readonly WorkflowScanResultCache _cache;

    private readonly Dictionary<EntityCategory, long> _defaultCounts = [];
    private readonly Dictionary<EntityCategory, long> _candidateCounts = [];

    /// <summary>
    /// Создаёт независимые приёмники пакетов сегментов и находок, относящиеся к одной аренде.
    /// </summary>
    internal LargeWorkflowScanAccumulator(
        IWorkflowBatchStore store,
        WorkflowJob job,
        Guid leaseId,
        ScanTextQueryHandler handler)
    {
        _segments = new WorkflowStagedBatchWriter<WorkflowSegment>(
            store,
            job.OwnerId,
            job.Id,
            leaseId,
            WorkflowBatchKind.Segments);

        _findings = new WorkflowStagedBatchWriter<BatchFinding>(
            store,
            job.OwnerId,
            job.Id,
            leaseId,
            WorkflowBatchKind.Findings);

        _cache = new WorkflowScanResultCache(handler);
    }

    /// <summary>
    /// Количество полностью принятых фрагментов документа.
    /// </summary>
    internal long SegmentCount { get; private set; }

    /// <summary>
    /// Суммарная длина обработанного текста в единицах UTF-16.
    /// </summary>
    internal long TextLength { get; private set; }

    /// <summary>
    /// Количество всех найденных кандидатов, включая пересечения.
    /// </summary>
    internal long CandidateCount { get; private set; }

    /// <summary>
    /// Количество исходно выбранных непересекающихся кандидатов.
    /// </summary>
    internal long SelectedCount { get; private set; }

    /// <summary>
    /// Проверяет последовательность сегмента, добавляет текст и его локальные кандидаты.
    /// </summary>
    internal async Task<OperationError?> AppendSegmentAsync(
        DocumentTextSegment segment,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (segment.Index != SegmentCount || segment.Text.Length > 1_000_000)
        {
            return WorkflowErrors.Input("anonymization.invalid_document");
        }

        OperationError? error = await _segments.AppendItemAsync(
            new WorkflowSegment(segment.Index, segment.Text),
            cancellationToken).ConfigureAwait(false);

        if (error is not null)
        {
            return error;
        }

        IReadOnlyList<FindingDto> findings = await _cache.GetAsync(
            segment.Text,
            cancellationToken).ConfigureAwait(false);

        Result<IReadOnlyList<FindingDto>, OperationError> closure = await ResidualCandidatePlanner.CloseDefaultAsync(
            segment.Text,
            findings,
            _cache,
            cancellationToken).ConfigureAwait(false);

        if (closure.Value is OperationError closureError)
        {
            return closureError;
        }

        findings = (IReadOnlyList<FindingDto>)closure.Value;

        if (findings.Count == 1)
        {
            BatchFinding candidate = CreateFindings(
                segment,
                findings,
                cancellationToken).Single();

            error = await _findings.AppendItemAsync(
                candidate,
                cancellationToken).ConfigureAwait(false);
        }
        else if (findings.Count > 1)
        {
            error = await _findings.AppendGroupAsync(
                CreateFindings(
                    segment,
                    findings,
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }

        if (error is not null)
        {
            return error;
        }

        SegmentCount++;
        TextLength += segment.Text.Length;

        return null;
    }

    /// <summary>
    /// Назначает стабильные номера кандидатов и отмечает исходный непересекающийся набор.
    /// </summary>
    private IEnumerable<BatchFinding> CreateFindings(
        DocumentTextSegment segment,
        IReadOnlyList<FindingDto> findings,
        CancellationToken cancellationToken)
    {
        long selectedEnd = 0;

        foreach (FindingDto finding in findings)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (finding.Start < 0 ||
                finding.Length <= 0 ||
                finding.Start > segment.Text.Length ||
                finding.Length > segment.Text.Length - finding.Start)
            {
                throw new InvalidDataException("Координаты находки выходят за фрагмент документа.");
            }

            bool selected = finding.Start >= selectedEnd;

            _candidateCounts[finding.Category] =
                _candidateCounts.GetValueOrDefault(finding.Category) + 1;

            if (selected)
            {
                selectedEnd = finding.Start + finding.Length;
                SelectedCount++;

                _defaultCounts[finding.Category] =
                    _defaultCounts.GetValueOrDefault(finding.Category) + 1;
            }

            yield return new BatchFinding(
                CandidateCount++,
                segment.Index,
                checked((int)finding.Start),
                checked((int)finding.Length),
                finding.Category,
                selected);
        }
    }

    /// <summary>
    /// Завершает только запись порций, не изменяя состояние задания и видимость поколения.
    /// </summary>
    internal async Task<OperationError?> FlushAsync(CancellationToken cancellationToken)
    {
        OperationError? error = await _segments.FlushAsync(cancellationToken).ConfigureAwait(false);

        if (error is not null)
        {
            return error;
        }

        error = await _findings.FlushAsync(cancellationToken).ConfigureAwait(false);

        if (error is not null)
        {
            return error;
        }

        if (_segments.Count != SegmentCount || _findings.Count != CandidateCount)
        {
            throw new InvalidDataException("Неполная последовательность порций анализа.");
        }

        return null;
    }

    /// <summary>
    /// Переносит проверенные счётчики в манифест после сохранения полного поколения.
    /// </summary>
    internal void CompleteManifest(
        LargeWorkflowManifest manifest,
        Guid analysisSetId)
    {
        manifest.AnalysisSetId = analysisSetId;
        manifest.Revision = 1;
        manifest.SegmentCount = SegmentCount;
        manifest.CandidateCount = CandidateCount;
        manifest.SelectedCount = SelectedCount;
        manifest.Mode = "all";
        manifest.PolicyEpoch = 0;
        manifest.CategoryCounts = new Dictionary<EntityCategory, long>(_defaultCounts);
        manifest.CandidateCountsByCategory = new Dictionary<EntityCategory, long>(_candidateCounts);
        manifest.CategorySelection.Clear();
        manifest.CategoryEpoch.Clear();
        manifest.OverrideDeltas.Clear();
        manifest.ManualFindings.Clear();
        manifest.ManualOverrides.Clear();
    }

    /// <summary>
    /// Убирает локальные буферы; незавершённое поколение остаётся неопубликованным.
    /// </summary>
    public void Dispose()
    {
        _findings.Dispose();
        _segments.Dispose();
    }
}

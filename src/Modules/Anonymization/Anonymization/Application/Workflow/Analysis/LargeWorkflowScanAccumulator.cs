using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Записывает сегменты и кандидатов одного рабочего поколения, не удерживая весь документ.
/// </summary>
/// <remarks>
/// Порции сохраняются только для заданной аренды. Публикация поколения выполняется отдельно, после успешного чтения и сброса всех буферов.
/// </remarks>
public sealed class LargeWorkflowScanAccumulator : IDisposable
{
    /// <summary>
    /// Приёмник последовательных порций исходных сегментов текущей аренды.
    /// </summary>
    private readonly WorkflowStagedBatchWriter<WorkflowSegment> _segments;

    /// <summary>
    /// Приёмник порций кандидатов с устойчивыми идентификаторами.
    /// </summary>
    private readonly WorkflowStagedBatchWriter<BatchFinding> _findings;

    /// <summary>
    /// Кеш результатов детектирования повторяющихся текстовых фрагментов.
    /// </summary>
    private readonly WorkflowScanResultCache _cache;

    /// <summary>
    /// Счётчики базового непересекающегося выбора по категориям.
    /// </summary>
    private readonly Dictionary<EntityCategory, long> _defaultCounts = [];

    /// <summary>
    /// Счётчики всех обнаруженных кандидатов по категориям.
    /// </summary>
    private readonly Dictionary<EntityCategory, long> _candidateCounts = [];

    /// <summary>
    /// Создаёт независимые приёмники пакетов сегментов и находок, относящиеся к одной аренде.
    /// </summary>
    /// <param name="store">Хранилище рабочих порций.</param>
    /// <param name="job">Снимок задания владельца.</param>
    /// <param name="leaseId">Идентификатор активной рабочей аренды.</param>
    /// <param name="handler">Обработчик запроса детектирования текста.</param>
    public LargeWorkflowScanAccumulator(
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
    public long SegmentCount { get; private set; }

    /// <summary>
    /// Суммарная длина обработанного текста в единицах UTF-16.
    /// </summary>
    public long TextLength { get; private set; }

    /// <summary>
    /// Количество пронумерованных кандидатов, включая пересечения.
    /// </summary>
    public long CandidateCount { get; private set; }

    /// <summary>
    /// Количество исходно выбранных непересекающихся кандидатов.
    /// </summary>
    public long SelectedCount { get; private set; }

    /// <summary>
    /// Проверяет последовательность сегмента, сохраняет его текст и обнаруженные кандидаты.
    /// </summary>
    /// <param name="segment">Входной текстовый сегмент с очередным индексом.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Null при успехе либо ожидаемый отказ при нарушении входного контракта, детектировании или сохранении.</returns>
    /// <remarks>
    /// При отказе уже сохранённые рабочие порции не публикуются, а счётчики могут отражать промежуточную обработку; продолжать эту обработку нельзя.
    /// </remarks>
    public async Task<OperationError?> AppendSegmentAsync(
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
    /// <param name="segment">Сегмент, в котором находятся совпадения.</param>
    /// <param name="findings">Упорядоченные локальные совпадения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Последовательность кандидатов с координатами, категорией и признаком начального выбора.</returns>
    /// <remarks>
    /// При перечислении обновляются счётчики всех кандидатов и исходного выбора.
    /// </remarks>
    /// <exception cref="InvalidDataException">Координаты находки выходят за фрагмент документа.</exception>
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
    /// Завершает запись порций без изменения этапа задания и видимости поколения.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Null при успешном сбросе буферов либо ожидаемый отказ хранилища.</returns>
    /// <exception cref="InvalidDataException">Количество записанных сегментов или кандидатов не соответствует накопленным счётчикам.</exception>
    public async Task<OperationError?> FlushAsync(CancellationToken cancellationToken)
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
    /// Переносит проверенные счётчики и исходную политику выбора в манифест.
    /// </summary>
    /// <param name="manifest">Манифест большого задания.</param>
    /// <param name="analysisSetId">Идентификатор завершённого поколения анализа.</param>
    /// <remarks>
    /// Вызывается после успешного сохранения всех порций. Сам метод не публикует поколение и не обновляет состояние задания в хранилище.
    /// </remarks>
    public void CompleteManifest(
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
    /// Освобождает локальные буферы приёмников, не публикуя незавершённое поколение.
    /// </summary>
    public void Dispose()
    {
        _findings.Dispose();
        _segments.Dispose();
    }
}

using System.Runtime.CompilerServices;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Последовательно объединяет опубликованные сегменты, кандидатов и индивидуальный выбор.
/// </summary>
/// <remarks>
/// Читает данные опубликованного анализа ограниченными порциями; проверяет порядок, валидность диапазонов и
/// счётчики манифеста. Не загружает весь документ и набор находок в память.
/// </remarks>
public sealed class LargeWorkflowSelectionReader
{
    /// <summary>
    /// Хранилище опубликованных порций сегментов и находок, а также индивидуального выбора.
    /// </summary>
    private readonly IWorkflowBatchStore _store;
    /// <summary>
    /// Контекст владельца и задания, которому принадлежат проверяемые данные.
    /// </summary>
    private readonly WorkflowMarkerScope _scope;
    /// <summary>
    /// Манифест с зафиксированными правилами выбора и ожидаемыми счётчиками.
    /// </summary>
    private readonly LargeWorkflowManifest _manifest;
    /// <summary>
    /// Идентификатор опубликованного поколения анализа, из которого читаются порции.
    /// </summary>
    private readonly Guid _analysisSetId;

    /// <summary>
    /// Создаёт читатель зафиксированных результатов анализа и выбора задания.
    /// </summary>
    /// <param name="store">Хранилище порций рабочего задания.</param>
    /// <param name="scope">Контекст владельца и задания.</param>
    /// <param name="manifest">Манифест задания, содержащий ссылки на поколения данных и параметры документа.</param>
    /// <param name="analysisSetId">Идентификатор опубликованного поколения анализа.</param>
    /// <exception cref="ArgumentNullException">Не передано хранилище, контекст или манифест.</exception>
    public LargeWorkflowSelectionReader(
        IWorkflowBatchStore store,
        WorkflowMarkerScope scope,
        LargeWorkflowManifest manifest,
        Guid analysisSetId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(manifest);

        _store = store;
        _scope = scope;
        _manifest = manifest;
        _analysisSetId = analysisSetId;
    }

    /// <summary>
    /// Возвращает один сегмент со всеми его кандидатами, не удерживая остальные сегменты.
    /// </summary>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Асинхронная последовательность исходных сегментов с зафиксированным выбором.</returns>
    /// <exception cref="InvalidDataException">Обнаружены несогласованные сегменты, кандидаты, координаты, порции или счётчики ревью.</exception>
    /// <remarks>
    /// Объединяет автоматические и ручные находки, проверяет их локальные диапазоны и сверяет общий объём с
    /// манифестом только после полного перечисления.
    /// </remarks>
    public async IAsyncEnumerable<ReviewedWorkflowSegment> ReadAsync(
        [EnumeratorCancellation] CancellationToken token)
    {
        if (_manifest.ManualFindings.Count > 256 ||
            _manifest.ManualFindings.Select(finding => finding.Id).Distinct().Count() != _manifest.ManualFindings.Count)
        {
            throw new InvalidDataException("Ручной выбор задания повреждён.");
        }

        ILookup<int, BatchFinding> manual = _manifest.ManualFindings.ToLookup(
            finding => finding.SegmentIndex);

        await using IAsyncEnumerator<ReviewedWorkflowFinding> findings = ReadFindingsAsync(token)
            .GetAsyncEnumerator(token);

        bool hasFinding = await findings.MoveNextAsync().ConfigureAwait(false);

        long segmentCount = 0;
        long candidateCount = 0;
        long selectedCount = 0;

        await foreach (WorkflowBatch batch in BatchWorkflowRecords.ReadBatchesAsync(
            _store,
            _scope.OwnerId,
            _scope.JobId,
            _analysisSetId,
            WorkflowBatchKind.Segments,
            token).ConfigureAwait(false))
        {
            WorkflowSegment[] segments = BatchWorkflowRecords.Deserialize<WorkflowSegment[]>(batch.Payload);

            if (batch.StartIndex != segmentCount ||
                batch.ItemCount != segments.Length ||
                segments.Length is <= 0 or > BatchWorkflowRecords.MaximumBatchItems)
            {
                throw new InvalidDataException("Последовательность сегментов задания повреждена.");
            }

            foreach (WorkflowSegment segment in segments)
            {
                token.ThrowIfCancellationRequested();

                if (segment.Index != segmentCount ||
                    segment.Text is null ||
                    segment.Text.Length > BatchedMarkerEngine.MaximumBatchTextLength)
                {
                    throw new InvalidDataException("Сегмент задания повреждён.");
                }

                segmentCount++;

                var reviewed = new List<ReviewedWorkflowFinding>();

                while (hasFinding && findings.Current.Finding.SegmentIndex == segment.Index)
                {
                    AddFinding(
                        segment,
                        reviewed,
                        findings.Current);

                    hasFinding = await findings.MoveNextAsync().ConfigureAwait(false);
                }

                if (hasFinding && findings.Current.Finding.SegmentIndex < segment.Index)
                {
                    throw new InvalidDataException("Кандидаты задания не упорядочены по сегментам.");
                }

                foreach (BatchFinding finding in manual[segment.Index])
                {
                    AddFinding(
                        segment,
                        reviewed,
                        new ReviewedWorkflowFinding(
                            finding,
                            BatchWorkflowRecords.IsSelected(
                                _manifest,
                                finding,
                                null)));
                }

                candidateCount += reviewed.Count;
                selectedCount += reviewed.Count(finding => finding.Selected);

                yield return new ReviewedWorkflowSegment(
                    segment,
                    reviewed);
            }
        }

        if (hasFinding ||
            segmentCount != _manifest.SegmentCount ||
            candidateCount != _manifest.CandidateCount + _manifest.ManualFindings.Count ||
            selectedCount != _manifest.SelectedCount)
        {
            throw new InvalidDataException("Сохранённые счётчики ревью не соответствуют результату.");
        }
    }

    /// <summary>
    /// Обходит автоматические кандидаты по непрерывному курсору и применяет выбор их порции.
    /// </summary>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Асинхронная последовательность автоматических находок с состоянием выбора.</returns>
    /// <exception cref="InvalidDataException">Нарушена последовательность порций, позиций или итогового счётчика кандидатов.</exception>
    /// <remarks>
    /// Сверяет глобальный номер кандидата и неубывающий индекс сегмента. Изменения выбора читаются отдельно
    /// для каждой порции.
    /// </remarks>
    private async IAsyncEnumerable<ReviewedWorkflowFinding> ReadFindingsAsync(
        [EnumeratorCancellation] CancellationToken token)
    {
        long nextIndex = 0;
        int previousSegment = -1;

        await foreach (WorkflowBatch batch in BatchWorkflowRecords.ReadBatchesAsync(
            _store,
            _scope.OwnerId,
            _scope.JobId,
            _analysisSetId,
            WorkflowBatchKind.Findings,
            token).ConfigureAwait(false))
        {
            BatchFinding[] findings = BatchWorkflowRecords.Deserialize<BatchFinding[]>(batch.Payload);

            if (batch.StartIndex != nextIndex ||
                batch.ItemCount != findings.Length ||
                findings.Length is <= 0 or > BatchWorkflowRecords.MaximumBatchItems)
            {
                throw new InvalidDataException("Последовательность кандидатов задания повреждена.");
            }

            BatchReviewOverrides? overrides = await BatchWorkflowRecords.ReadOverridesAsync(
                _store,
                _scope.OwnerId,
                _scope.JobId,
                _analysisSetId,
                batch.StartIndex,
                token).ConfigureAwait(false);

            foreach (BatchFinding finding in findings)
            {
                token.ThrowIfCancellationRequested();

                if (finding.Id != nextIndex ||
                    finding.SegmentIndex < previousSegment ||
                    finding.SegmentIndex < 0)
                {
                    throw new InvalidDataException("Позиция кандидата задания повреждена.");
                }

                nextIndex++;
                previousSegment = finding.SegmentIndex;

                yield return new ReviewedWorkflowFinding(
                    finding,
                    BatchWorkflowRecords.IsSelected(
                        _manifest,
                        finding,
                        overrides));
            }
        }

        if (nextIndex != _manifest.CandidateCount)
        {
            throw new InvalidDataException("Общее число кандидатов задания повреждено.");
        }
    }

    /// <summary>
    /// Проверяет локальные границы кандидата перед использованием в текущем сегменте.
    /// </summary>
    /// <param name="segment">Исходный текстовый сегмент документа.</param>
    /// <param name="reviewed">Список проверенных кандидатов текущего сегмента.</param>
    /// <param name="finding">Новый кандидат с зафиксированным состоянием выбора.</param>
    /// <exception cref="InvalidDataException">Кандидат нарушает ограничение числа находок либо выходит за границы допустимого сегмента.</exception>
    /// <remarks>
    /// Проверяет ограничение числа кандидатов, допустимость диапазона внутри текста и категорию находки.
    /// </remarks>
    private static void AddFinding(
        WorkflowSegment segment,
        List<ReviewedWorkflowFinding> reviewed,
        ReviewedWorkflowFinding finding)
    {
        if (reviewed.Count >= 1_000_000 ||
            !TextRange.TryCreate(
                finding.Finding.Start,
                finding.Finding.Length,
                out TextRange range,
                out _) ||
            SourceText.ValidateRangeCore(
                segment.Text.AsSpan(),
                0,
                range) is not null ||
            !Finding.TryCreate(
                range,
                finding.Finding.Category,
                out _,
                out _))
        {
            throw new InvalidDataException("Кандидат выходит за границы допустимого сегмента.");
        }

        reviewed.Add(finding);
    }
}

/// <summary>
/// Содержит кандидата текущего сегмента с зафиксированным состоянием выбора.
/// </summary>
/// <param name="Finding">Кандидат чувствительных данных из анализа или ручного выбора.</param>
/// <param name="Selected">Признак того, что кандидат выбран для обезличивания.</param>
public sealed record ReviewedWorkflowFinding(
    BatchFinding Finding,
    bool Selected);

/// <summary>
/// Содержит исходный сегмент и его ограниченный набор кандидатов.
/// </summary>
/// <param name="Segment">Исходный текстовый сегмент.</param>
/// <param name="Findings">Проверенные кандидаты данного сегмента и их выбор.</param>
public sealed record ReviewedWorkflowSegment(
    WorkflowSegment Segment,
    IReadOnlyList<ReviewedWorkflowFinding> Findings);

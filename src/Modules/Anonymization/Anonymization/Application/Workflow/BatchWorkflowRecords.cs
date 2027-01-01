using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Кандидат с постоянным номером и признаком исходного непересекающегося выбора.
/// </summary>
internal sealed record BatchFinding(
    long Id,
    int SegmentIndex,
    int Start,
    int Length,
    EntityCategory Category,
    bool DefaultSelected);

/// <summary>
/// Индивидуальный выбор кандидата в указанной эпохе категории.
/// </summary>
internal sealed record BatchSelectionOverride(long Epoch, bool Selected);

/// <summary>
/// Изменения выбора для одной сохранённой порции кандидатов.
/// </summary>
internal sealed record BatchReviewOverrides(Dictionary<long, BatchSelectionOverride> Changes);

/// <summary>
/// Результат завершённого этапа с компактным манифестом и безопасным кодом отказа.
/// </summary>
internal sealed record LargeWorkflowOutcome(WorkflowStage Stage, byte[] Payload, string? ErrorCode = null);

/// <summary>
/// Сериализует отдельные порции и читает их последовательно, ограничивая память.
/// </summary>
internal static class BatchWorkflowRecords
{
    internal const int MaximumBatchBytes = 4 * 1024 * 1024;
    internal const int MaximumBatchItems = 65_536;

    private static readonly JsonSerializerOptions _options = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    internal static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, _options);

    internal static T Deserialize<T>(byte[] value) =>
        JsonSerializer.Deserialize<T>(value, _options) ?? throw new InvalidDataException("Порция результата повреждена.");

    internal static bool IsSelected(
        LargeWorkflowManifest manifest,
        BatchFinding finding,
        BatchReviewOverrides? overrides)
    {
        BatchSelectionOverride? change;

        if ((manifest.ManualOverrides.TryGetValue(finding.Id, out change) ||
            overrides?.Changes.TryGetValue(finding.Id, out change) is true) &&
            change is not null && change.Epoch == manifest.GetCategoryEpoch(finding.Category))
        {
            return change.Selected;
        }

        return finding.DefaultSelected && manifest.IsCategorySelected(finding.Category);
    }

    /// <summary>
    /// Обходит опубликованные порции одной категории данных через ограниченный курсор.
    /// </summary>
    internal static async IAsyncEnumerable<WorkflowBatch> ReadBatchesAsync(
        IWorkflowBatchStore store,
        Guid ownerId,
        Guid jobId,
        Guid setId,
        WorkflowBatchKind kind,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long cursor = -1;

        while (true)
        {
            Result<WorkflowBatchPage, OperationError> page = await store.ReadPageAsync(
                ownerId,
                jobId,
                setId,
                kind,
                cursor,
                1,
                cancellationToken).ConfigureAwait(false);

            if (page.Value is OperationError)
            {
                throw new InvalidDataException("Не удалось получить порцию результата.");
            }

            var result = (WorkflowBatchPage)page.Value;

            foreach (WorkflowBatch batch in result.Batches)
            {
                yield return batch;
            }

            if (result.NextCursor is not long next)
            {
                yield break;
            }

            if (next <= cursor)
            {
                throw new InvalidDataException("Некорректный курсор порции результата.");
            }

            cursor = next;
        }
    }

    /// <summary>
    /// Читает индивидуальные изменения выбора для данной опубликованной порции.
    /// </summary>
    internal static async Task<BatchReviewOverrides?> ReadOverridesAsync(
        IWorkflowBatchStore store,
        Guid ownerId,
        Guid jobId,
        Guid setId,
        long startIndex,
        CancellationToken cancellationToken)
    {
        WorkflowBatch? batch = await store.ReadReviewBatchAsync(
            ownerId,
            jobId,
            setId,
            startIndex,
            cancellationToken).ConfigureAwait(false);

        return batch is null ? null : Deserialize<BatchReviewOverrides>(batch.Payload);
    }
}

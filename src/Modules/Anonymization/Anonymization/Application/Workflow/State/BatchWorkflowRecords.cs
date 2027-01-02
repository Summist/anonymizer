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
/// <param name="Id">Стабильный идентификатор объекта.</param>
/// <param name="SegmentIndex">Индекс сегмента в документе.</param>
/// <param name="Start">Начало диапазона в UTF-16 относительно сегмента.</param>
/// <param name="Length">Длина диапазона в UTF-16.</param>
/// <param name="Category">Категория найденных данных.</param>
/// <param name="DefaultSelected">Признак исходного непересекающегося выбора.</param>
public sealed record BatchFinding(
    long Id,
    int SegmentIndex,
    int Start,
    int Length,
    EntityCategory Category,
    bool DefaultSelected);

/// <summary>
/// Индивидуальный выбор кандидата в указанной эпохе категории.
/// </summary>
/// <param name="Epoch">Эпоха политики выбора категории.</param>
/// <param name="Selected">Явно заданное состояние выбора.</param>
public sealed record BatchSelectionOverride(long Epoch, bool Selected);

/// <summary>
/// Изменения выбора для одной сохранённой порции кандидатов.
/// </summary>
/// <param name="Changes">Индивидуальные изменения выбора кандидатов.</param>
public sealed record BatchReviewOverrides(Dictionary<long, BatchSelectionOverride> Changes);

/// <summary>
/// Результат завершённого этапа с компактным манифестом и безопасным кодом отказа.
/// </summary>
/// <param name="Stage">Итоговый этап задания.</param>
/// <param name="Payload">Сериализованный снимок задания.</param>
/// <param name="ErrorCode">Безопасный код отказа либо null.</param>
public sealed record LargeWorkflowOutcome(WorkflowStage Stage, byte[] Payload, string? ErrorCode = null);

/// <summary>
/// Сериализует отдельные порции и читает их последовательно, ограничивая память.
/// </summary>
public static class BatchWorkflowRecords
{
    /// <summary>
    /// Максимальный размер сериализованной порции.
    /// </summary>
    public const int MaximumBatchBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Максимальное количество элементов одной порции.
    /// </summary>
    public const int MaximumBatchItems = 65_536;

    /// <summary>
    /// Параметры сериализации JSON с поддержкой Unicode.
    /// </summary>
    private static readonly JsonSerializerOptions _options = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    /// <summary>
    /// Сериализует значение в UTF-8 JSON.
    /// </summary>
    /// <typeparam name="T">Тип сериализуемого элемента.</typeparam>
    /// <param name="value">Сериализуемое значение.</param>
    /// <returns>Байты сериализованного JSON.</returns>
    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, _options);

    /// <summary>
    /// Восстанавливает значение из UTF-8 JSON.
    /// </summary>
    /// <typeparam name="T">Тип сериализуемого элемента.</typeparam>
    /// <param name="value">Сериализованное содержимое порции.</param>
    /// <returns>Десериализованное значение.</returns>
    /// <remarks>
    /// Отсутствующее значение считается повреждением порции.
    /// </remarks>
    public static T Deserialize<T>(byte[] value) =>
        JsonSerializer.Deserialize<T>(value, _options) ?? throw new InvalidDataException("Порция результата повреждена.");

    /// <summary>
    /// Определяет итоговый выбор кандидата по его категории и индивидуальному изменению.
    /// </summary>
    /// <param name="manifest">Манифест текущей политики выбора.</param>
    /// <param name="finding">Проверяемый кандидат.</param>
    /// <param name="overrides">Изменения выбора в сохранённой порции либо null.</param>
    /// <returns>Признак итогового выбора кандидата.</returns>
    /// <remarks>
    /// Учитывается только изменение в актуальной эпохе категории; без него действует исходный выбор и политика категории.
    /// </remarks>
    public static bool IsSelected(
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
    /// <param name="store">Хранилище пакетов задания.</param>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="setId">Идентификатор поколения пакетов.</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Асинхронная последовательность опубликованных порций.</returns>
    /// <remarks>
    /// Некорректный курсор или отказ чтения прерывает обход.
    /// </remarks>
    public static async IAsyncEnumerable<WorkflowBatch> ReadBatchesAsync(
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
    /// <param name="store">Хранилище пакетов задания.</param>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="setId">Идентификатор поколения пакетов.</param>
    /// <param name="startIndex">Начальный индекс опубликованной порции.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Индивидуальные изменения либо null при их отсутствии.</returns>
    public static async Task<BatchReviewOverrides?> ReadOverridesAsync(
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

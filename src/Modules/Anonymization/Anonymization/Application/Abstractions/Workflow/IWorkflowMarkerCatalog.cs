using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Получает защищённые записи каталога без материализации всего задания.
/// </summary>
public interface IWorkflowMarkerCatalog
{
    /// <summary>
    /// Выделяет стабильный номер либо возвращает запись с тем же точным оригиналом и категорией.
    /// </summary>
    /// <remarks>
    /// Запись создаётся только при актуальной аренде. Поиск исходных значений использует
    /// закрытый индекс, а совпадение проверяется по расшифрованному оригиналу.
    /// </remarks>
    Task<Result<MarkerEntry, OperationError>> GetOrCreateAsync(
        WorkflowMarkerScope scope,
        EntityCategory category,
        string original,
        byte[] key,
        CancellationToken token);

    /// <summary>
    /// Выделяет маркеры для ограниченного набора значений в порядке запроса.
    /// </summary>
    /// <remarks>
    /// Реализации хранилища должны объединять материализацию и членство в транзакцию.
    /// При повторах результат содержит одну и ту же запись на каждой соответствующей позиции.
    /// </remarks>
    async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetOrCreateBatchAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<WorkflowMarkerValue> values,
        byte[] key,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(values);

        var entries = new List<MarkerEntry>(values.Count);

        foreach (WorkflowMarkerValue value in values)
        {
            Result<MarkerEntry, OperationError> result = await GetOrCreateAsync(
                scope,
                value.Category,
                value.Original,
                key,
                token).ConfigureAwait(false);

            if (result.Value is OperationError error)
            {
                return error;
            }

            entries.Add((MarkerEntry)result.Value);
        }

        return entries;
    }

    /// <summary>
    /// Читает запись указанного задания и поколения, проверяя владельца и рабочую аренду.
    /// </summary>
    /// <remarks>
    /// При восстановлении разрешено только опубликованное поколение каталога.
    /// При проверке экспорта допускается текущее неопубликованное поколение.
    /// </remarks>
    Task<Result<MarkerEntry, OperationError>> GetByIdAsync(
        WorkflowMarkerScope scope,
        long id,
        bool publishedOnly,
        CancellationToken token);

    /// <summary>
    /// Читает ограниченный набор маркеров указанного поколения в порядке запроса.
    /// </summary>
    /// <remarks>
    /// Отсутствие хотя бы одной запрошенной записи означает отказ всей операции.
    /// Повторяющиеся идентификаторы сохраняют свои позиции в результате.
    /// </remarks>
    async Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetByIdsAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<long> ids,
        bool publishedOnly,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var entries = new List<MarkerEntry>(ids.Count);

        foreach (long id in ids)
        {
            Result<MarkerEntry, OperationError> result = await GetByIdAsync(
                scope,
                id,
                publishedOnly,
                token).ConfigureAwait(false);

            if (result.Value is OperationError error)
            {
                return error;
            }

            entries.Add((MarkerEntry)result.Value);
        }

        return entries;
    }
}

/// <summary>
/// Ограничивает операции с каталогом владельцем, заданием, поколением и рабочей арендой.
/// </summary>
public sealed record WorkflowMarkerScope(
    Guid OwnerId,
    Guid JobId,
    Guid GenerationId,
    Guid LeaseId)
{
    /// <summary>
    /// Возвращает безопасное описание без идентификаторов.
    /// </summary>
    public override string ToString()
    {
        return nameof(WorkflowMarkerScope);
    }
}

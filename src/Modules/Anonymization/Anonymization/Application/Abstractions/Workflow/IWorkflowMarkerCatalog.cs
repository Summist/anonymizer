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

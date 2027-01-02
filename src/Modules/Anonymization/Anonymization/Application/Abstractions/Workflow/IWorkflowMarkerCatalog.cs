using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Получает защищённые записи каталога без материализации всего задания.
/// </summary>
/// <remarks>
/// Порт отделяет замену и восстановление от способа хранения каталога.
/// Оригиналы и криптографический ключ не предназначены для журналирования; получение записи зависит от области доступа и рабочей аренды.
/// </remarks>
public interface IWorkflowMarkerCatalog
{
    /// <summary>
    /// Выделяет стабильный номер либо возвращает запись с тем же точным оригиналом и категорией.
    /// </summary>
    /// <param name="scope">Контекст владельца, задания, поколения каталога и рабочей аренды.</param>
    /// <param name="category">Категория значения, участвующая в идентификации записи.</param>
    /// <param name="original">Точное исходное значение, подлежащее замене.</param>
    /// <param name="key">Секретный ключ, используемый для проверки подлинности и формирования маркеров.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Новая или ранее выделенная запись каталога либо безопасный отказ.</returns>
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
    /// <param name="scope">Контекст владельца, задания, поколения каталога и рабочей аренды.</param>
    /// <param name="values">Ограниченный набор пар категории и точного исходного значения в требуемом порядке.</param>
    /// <param name="key">Секретный ключ, используемый для проверки подлинности и формирования маркеров.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Записи в порядке исходных значений либо безопасный отказ всей операции.</returns>
    /// <remarks>
    /// Реализации хранилища должны объединять материализацию и членство в транзакцию.
    /// При повторах результат содержит одну и ту же запись на каждой соответствующей позиции.
    /// </remarks>
    Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetOrCreateBatchAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<WorkflowMarkerValue> values,
        byte[] key,
        CancellationToken token);

    /// <summary>
    /// Читает запись указанного задания и поколения, проверяя владельца и рабочую аренду.
    /// </summary>
    /// <param name="scope">Контекст владельца, задания, поколения каталога и рабочей аренды.</param>
    /// <param name="id">Стабильный числовой идентификатор записи каталога.</param>
    /// <param name="publishedOnly">Признак обязательности опубликованного поколения при чтении.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Доступная запись каталога либо безопасный отказ.</returns>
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
    /// <param name="scope">Контекст владельца, задания, поколения каталога и рабочей аренды.</param>
    /// <param name="ids">Ограниченный набор стабильных идентификаторов в требуемом порядке.</param>
    /// <param name="publishedOnly">Признак обязательности опубликованного поколения при чтении.</param>
    /// <param name="token">Токен отмены операции.</param>
    /// <returns>Записи в порядке запрошенных идентификаторов либо безопасный отказ всей операции.</returns>
    /// <remarks>
    /// Отсутствие хотя бы одной запрошенной записи означает отказ всей операции.
    /// Повторяющиеся идентификаторы сохраняют свои позиции в результате.
    /// </remarks>
    Task<Result<IReadOnlyList<MarkerEntry>, OperationError>> GetByIdsAsync(
        WorkflowMarkerScope scope,
        IReadOnlyList<long> ids,
        bool publishedOnly,
        CancellationToken token);
}

/// <summary>
/// Ограничивает операции с каталогом владельцем, заданием, поколением и рабочей арендой.
/// </summary>
/// <param name="OwnerId">Идентификатор владельца задания.</param>
/// <param name="JobId">Идентификатор задания.</param>
/// <param name="GenerationId">Идентификатор поколения каталога, с которым выполняется операция.</param>
/// <param name="LeaseId">Идентификатор рабочей аренды исполнителя.</param>
/// <remarks>
/// При выделении новых записей поколение соответствует текущей рабочей аренде; при восстановлении читается опубликованное поколение каталога.
/// </remarks>
public sealed record WorkflowMarkerScope(
    Guid OwnerId,
    Guid JobId,
    Guid GenerationId,
    Guid LeaseId)
{
    /// <summary>
    /// Возвращает безопасное описание без идентификаторов.
    /// </summary>
    /// <returns>Имя типа без идентификаторов области.</returns>
    public override string ToString()
    {
        return nameof(WorkflowMarkerScope);
    }
}

/// <summary>
/// Исходное значение и категория для пакетного выделения маркеров.
/// </summary>
/// <param name="Category">Категория исходного значения.</param>
/// <param name="Original">Точное исходное значение, не предназначенное для журналирования.</param>
public sealed record WorkflowMarkerValue(
    EntityCategory Category,
    string Original)
{
    /// <summary>
    /// Возвращает безопасное описание без исходного значения.
    /// </summary>
    /// <returns>Имя типа без исходного значения.</returns>
    public override string ToString()
    {
        return nameof(WorkflowMarkerValue);
    }
}

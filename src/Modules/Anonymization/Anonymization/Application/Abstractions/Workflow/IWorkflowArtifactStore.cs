using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Workflow;

/// <summary>
/// Хранит приватные артефакты порциями, не материализуя файл целиком.
/// </summary>
/// <remarks>
/// Application управляет жизненным циклом артефактов, Infrastructure реализует физическое хранение,
/// Presentation использует прикладной сценарий передачи. Порт публичен для реализации и подмены хранилища;
/// межмодульное взаимодействие должно проходить через выделенные Contracts, а не зависеть от протокола порций.
/// Проверка владельца и разрешений остаётся обязательной независимо от модификатора доступа.
/// </remarks>
public interface IWorkflowArtifactStore
{
    /// <summary>
    /// Создаёт незавершённый приватный артефакт без содержимого.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="expectedLength">Ожидаемая длина файла в байтах; <see langword="null"/> означает, что итоговая длина заранее неизвестна.</param>
    /// <param name="metadata">Внутренние метаданные передачи; пустой массив допустим для служебного артефакта.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Начальное состояние незавершённого артефакта либо безопасный отказ ограничения.</returns>
    /// <remarks>
    /// При создании проверяются допустимый размер и квоты владельца.
    /// </remarks>
    Task<Result<WorkflowArtifact, OperationError>> CreateAsync(
        Guid ownerId,
        long? expectedLength,
        byte[] metadata,
        CancellationToken cancellationToken);

    /// <summary>
    /// Записывает следующую порцию артефакта с проверкой порядка и целостности.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="artifactId">Идентификатор артефакта владельца.</param>
    /// <param name="chunkIndex">Индекс порции с нуля; новая порция продолжает уже принятый диапазон.</param>
    /// <param name="content">Байты одной непустой порции, не превышающей <see cref="WorkflowArtifact.ChunkSize"/>.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Обновлённое состояние артефакта либо безопасный отказ размера, квоты, принадлежности или порядка записи.</returns>
    /// <remarks>
    /// Идентичный повтор ранее принятой порции не увеличивает длину файла; повтор с иным содержимым отклоняется.
    /// Новая порция не записывается после завершения артефакта.
    /// </remarks>
    Task<Result<WorkflowArtifact, OperationError>> AppendAsync(
        Guid ownerId,
        Guid artifactId,
        int chunkIndex,
        byte[] content,
        CancellationToken cancellationToken);

    /// <summary>
    /// Создаёт поток последовательной записи для уже созданного пустого артефакта.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца.</param>
    /// <param name="artifactId">Идентификатор созданного незавершённого артефакта.</param>
    /// <returns>Сеанс записи с потоком и явным завершением артефакта.</returns>
    /// <remarks>
    /// Открытие сеанса не публикует результат. При отказе вызывающий сценарий удаляет незавершённый артефакт.
    /// </remarks>
    IWorkflowArtifactWriteSession OpenWrite(Guid ownerId, Guid artifactId);

    /// <summary>
    /// Помечает полностью записанный артефакт готовым к чтению.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="artifactId">Идентификатор артефакта владельца.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённое состояние артефакта либо безопасный отказ.</returns>
    /// <remarks>
    /// Публикация содержимого требует ненулевой длины и совпадения с ожидаемой длиной, если она задана.
    /// Повторное завершение уже готового артефакта возвращает его состояние.
    /// </remarks>
    Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Читает манифест артефакта указанного владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="artifactId">Идентификатор артефакта владельца.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Состояние артефакта либо <see langword="null"/>, если он отсутствует или не принадлежит владельцу.</returns>
    /// <remarks>
    /// Операция не материализует содержимое файла.
    /// </remarks>
    Task<WorkflowArtifact?> GetAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Возвращает кандидатов для возобновления и очистки передач владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Снимки артефактов с метаданными передачи; пустой список допустим.</returns>
    /// <remarks>
    /// Завершение записи байтов и привязка загрузки к заданию являются разными этапами.
    /// Поэтому список может включать артефакт с готовым содержимым, а прикладной сценарий проверяет привязку к заданию и срок жизни.
    /// </remarks>
    Task<IReadOnlyList<WorkflowArtifact>> ListIncompleteAsync(
        Guid ownerId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Открывает поток чтения завершённого приватного артефакта.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="artifactId">Идентификатор артефакта владельца.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Поток чтения готового артефакта либо безопасный отказ отсутствия или незавершённости.</returns>
    /// <remarks>
    /// Получатель освобождает возвращённый поток. Чтение выполняется порциями без загрузки целого файла в память.
    /// </remarks>
    Task<Result<Stream, OperationError>> OpenReadAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Удаляет артефакт только в области указанного владельца.
    /// </summary>
    /// <param name="ownerId">Идентификатор владельца, от имени которого выполняется операция.</param>
    /// <param name="artifactId">Идентификатор артефакта владельца.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача завершается после удаления либо при отсутствии артефакта данного владельца.</returns>
    /// <remarks>
    /// Вызывающий сценарий определяет, можно ли удалять артефакт, связанный с заданием.
    /// </remarks>
    Task DeleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Представляет последовательную запись артефакта с отдельной операцией завершения.
/// </summary>
/// <remarks>
/// Поток и сеанс принадлежат вызывающему сценарию; освобождение без завершения не публикует результат.
/// </remarks>
public interface IWorkflowArtifactWriteSession : IAsyncDisposable
{
    /// <summary>
    /// Возвращает поток, в который адаптер документа записывает результат.
    /// </summary>
    Stream Stream { get; }

    /// <summary>
    /// Сохраняет последний блок и завершает артефакт после успешной записи документа.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённый артефакт или безопасный отказ хранилища.</returns>
    Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Состояние артефакта и контрольные суммы принятых порций.
/// </summary>
/// <param name="Id">Идентификатор артефакта.</param>
/// <param name="ExpectedLength">Ожидаемая длина содержимого в байтах либо <see langword="null"/>.</param>
/// <param name="Length">Фактически принятая длина содержимого в байтах.</param>
/// <param name="IsComplete">Признак завершённости записи файла; не означает привязку передачи к заданию.</param>
/// <param name="CreatedAt">Время создания артефакта UTC.</param>
/// <param name="Metadata">Внутренние метаданные передачи или пустой массив для служебного артефакта.</param>
/// <param name="ChunkHashes">Контрольные суммы принятых порций в порядке их индексов.</param>
/// <remarks>
/// Представляет манифест файлового протокола, доступный реализациям публичного порта хранилища, а не результат внешнего API.
/// Пользовательский интерфейс получает безопасное состояние загрузки через прикладные сценарии;
/// метаданные и контрольные суммы не предназначены для межмодульной передачи или журналирования.
/// </remarks>
public sealed record WorkflowArtifact(
    Guid Id,
    long? ExpectedLength,
    long Length,
    bool IsComplete,
    DateTimeOffset CreatedAt,
    byte[] Metadata,
    IReadOnlyList<string> ChunkHashes)
{
    /// <summary>
    /// Максимальный размер одной порции артефакта в байтах (4 МиБ).
    /// </summary>
    /// <remarks>
    /// Хранилище, поток записи и сервис передачи используют единый размер порции.
    /// Потребители сетевого API получают актуальный размер через прикладной контракт передачи.
    /// </remarks>
    public const int ChunkSize = 4 * 1024 * 1024;
    /// <summary>
    /// Максимальная длина содержимого одного артефакта в байтах (1 ГиБ).
    /// </summary>
    /// <remarks>
    /// Хранилище и прикладные сервисы применяют один и тот же верхний предел при проверке или приёме содержимого.
    /// Это ограничение протокола артефактов; другие сценарии могут вводить более строгие пределы.
    /// </remarks>
    public const long MaximumLength = 1024L * 1024 * 1024;

    /// <summary>
    /// Возвращает краткое диагностическое описание без содержимого и метаданных.
    /// </summary>
    /// <returns>Строка с идентификатором артефакта и длиной принятого содержимого.</returns>
    public override string ToString() => $"WorkflowArtifact {{ Id = {Id}, Length = {Length} }}";
}

namespace Anonymizer.Infrastructure.Outbox;

/// <summary>
/// Определяет атомарную обработку одной записи исходящей очереди модуля.
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Захватывает доступное сообщение, выполняет обработку и сохраняет её результат.
    /// </summary>
    /// <param name="nowUtc">Момент отбора готовых к обработке записей.</param>
    /// <param name="process">Действие над захваченным сообщением, фиксирующее результат попытки в модели.</param>
    /// <param name="cancellationToken">Токен отмены всей операции.</param>
    /// <returns>Признак того, была ли обработана доступная запись.</returns>
    /// <remarks>
    /// Блокировка сохраняется до фиксации результата. Исключение или отмена
    /// откатывают изменения исходящей очереди и освобождают запись.
    /// </remarks>
    Task<bool> ProcessNextAsync(
        DateTimeOffset nowUtc,
        Func<OutboxMessage, CancellationToken, Task> process,
        CancellationToken cancellationToken);
}

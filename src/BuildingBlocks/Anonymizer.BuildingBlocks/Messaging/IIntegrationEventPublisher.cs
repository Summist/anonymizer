namespace Anonymizer.BuildingBlocks.Messaging;

/// <summary>
/// Определяет контракт постановки интеграционного события на надёжную публикацию.
/// </summary>
/// <remarks>
/// Событие сохраняется в исходящей очереди модуля в рамках той же транзакции,
/// что и бизнес-изменения. Реализация не фиксирует транзакцию самостоятельно
/// и не отправляет событие непосредственно его получателям.
/// </remarks>
public interface IIntegrationEventPublisher
{
    /// <summary>
    /// Асинхронно подготавливает событие к сохранению в исходящей очереди.
    /// </summary>
    /// <param name="integrationEvent">Событие, которое необходимо опубликовать.</param>
    /// <param name="cancellationToken">Токен для отмены операции.</param>
    /// <returns>Задача, завершающаяся после подготовки события к сохранению.</returns>
    /// <exception cref="OperationCanceledException">Операция отменена через <paramref name="cancellationToken"/>.</exception>
    Task PublishAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken);
}

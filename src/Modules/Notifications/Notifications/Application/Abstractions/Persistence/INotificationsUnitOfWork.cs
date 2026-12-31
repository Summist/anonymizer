namespace Anonymizer.Notifications.Application.Abstractions.Persistence;

/// <summary>
/// Сохраняет изменения, подготовленные в текущем контексте модуля уведомлений.
/// </summary>
public interface INotificationsUnitOfWork
{
    /// <summary>
    /// Записывает подготовленные изменения в хранилище модуля.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после сохранения изменений.</returns>
    /// <remarks>
    /// При обработке входящего события запись выполняется в транзакции <c>Inbox</c>.
    /// Транзакцию фиксирует процессор <c>Inbox</c> после обновления квитанции.
    /// Технические ошибки сохранения передаются вызывающему коду как исключения.
    /// </remarks>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

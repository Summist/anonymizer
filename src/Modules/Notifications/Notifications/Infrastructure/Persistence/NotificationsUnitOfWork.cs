using Anonymizer.Notifications.Application.Abstractions.Persistence;

namespace Anonymizer.Notifications.Infrastructure.Persistence;

/// <summary>
/// Сохраняет подготовленные изменения модуля уведомлений.
/// </summary>
/// <param name="db">Контекст текущей обработки события.</param>
internal sealed class NotificationsUnitOfWork(NotificationsDbContext db) : INotificationsUnitOfWork
{
    /// <summary>
    /// Записывает изменения в действующей транзакции получателя.
    /// </summary>
    /// <param name="cancellationToken">Отмена сохранения.</param>
    /// <returns>Задача записи изменений.</returns>
    /// <exception cref="OperationCanceledException">Сохранение отменено.</exception>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Транзакцию зафиксирует процессор после обновления квитанции.
        return db.SaveChangesAsync(cancellationToken);
    }
}

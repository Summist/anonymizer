using Anonymizer.Notifications.Application.Abstractions.Persistence;

namespace Anonymizer.Notifications.Infrastructure.Persistence;

/// <summary>
/// Сохраняет подготовленные изменения модуля уведомлений.
/// </summary>
internal sealed class NotificationsUnitOfWork : INotificationsUnitOfWork
{
    /// <summary>
    /// Контекст текущей обработки события.
    /// </summary>
    private readonly NotificationsDbContext _dbContext;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="dbContext">Контекст текущей обработки события.</param>
    public NotificationsUnitOfWork(NotificationsDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <summary>
    /// Записывает изменения в действующей транзакции получателя.
    /// </summary>
    /// <param name="cancellationToken">Отмена сохранения.</param>
    /// <returns>Задача записи изменений.</returns>
    /// <exception cref="OperationCanceledException">Сохранение отменено.</exception>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Транзакцию зафиксирует процессор после обновления квитанции.
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}

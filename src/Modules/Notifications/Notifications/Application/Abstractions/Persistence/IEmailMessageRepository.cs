using Anonymizer.Notifications.Domain.Emails;

namespace Anonymizer.Notifications.Application.Abstractions.Persistence;

/// <summary>
/// Подготавливает исходящие письма к сохранению в очереди модуля уведомлений.
/// </summary>
public interface IEmailMessageRepository
{
    /// <summary>
    /// Добавляет новое письмо в текущий контекст без записи в хранилище.
    /// </summary>
    /// <param name="message">Письмо, созданное для одного получателя.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после добавления письма в контекст.</returns>
    /// <remarks>
    /// Подготовленные изменения сохраняет <see cref="INotificationsUnitOfWork.SaveChangesAsync"/>.
    /// Репозиторий не отправляет письмо и не управляет транзакцией.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// Параметр <paramref name="message"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task AddAsync(
        EmailMessage message,
        CancellationToken cancellationToken);
}

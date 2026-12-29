using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

namespace Anonymizer.Notifications.Infrastructure.Persistence.Repositories;

/// <summary>
/// Подготавливает письма для записи в очередь модуля.
/// </summary>
/// <param name="db">Контекст текущей обработки события.</param>
internal sealed class EmailMessageRepository(NotificationsDbContext db) : IEmailMessageRepository
{
    /// <summary>
    /// Добавляет письмо в контекст до сохранения единицей работы.
    /// </summary>
    /// <param name="message">Проверенное доменом письмо.</param>
    /// <param name="cancellationToken">Отмена добавления.</param>
    /// <returns>Завершённая задача после добавления письма.</returns>
    /// <exception cref="ArgumentNullException">Письмо не передано.</exception>
    /// <exception cref="OperationCanceledException">Добавление отменено.</exception>
    public Task AddAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // Идентификатор уже назначен доменом, обращение к базе здесь не требуется.
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        db.EmailMessages.Add(message);
        return Task.CompletedTask;
    }
}

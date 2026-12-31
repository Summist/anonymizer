using Anonymizer.Notifications.Domain.Emails;

using Microsoft.EntityFrameworkCore;

namespace Anonymizer.Notifications.Infrastructure.Persistence;

/// <summary>
/// Удаляет завершённые письма по истечении срока хранения.
/// </summary>
internal sealed class EmailMessageCleanup
{
    /// <summary>
    /// Фабрика отдельного контекста для каждой пачки.
    /// </summary>
    private readonly IDbContextFactory<NotificationsDbContext> _factory;

    /// <summary>
    /// Создаёт обработчик очистки почтовой очереди.
    /// </summary>
    /// <param name="factory">Фабрика контекстов уведомлений.</param>
    public EmailMessageCleanup(IDbContextFactory<NotificationsDbContext> factory)
    {
        // Между запусками контекст базы не удерживаем.
        ArgumentNullException.ThrowIfNull(factory);

        _factory = factory;
    }

    /// <summary>
    /// Удаляет одну пачку начиная с самых старых завершённых писем.
    /// </summary>
    /// <param name="status">Отправка или окончательный отказ.</param>
    /// <param name="cutoff">Исключающая граница времени завершения.</param>
    /// <param name="batchSize">Максимальное число удаляемых строк.</param>
    /// <param name="cancellationToken">Отмена запроса.</param>
    /// <returns>Число фактически удалённых писем.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Недопустимый статус или размер пачки.</exception>
    public async Task<int> DeleteBatchAsync(
        EmailMessageStatus status,
        DateTimeOffset cutoff,
        int batchSize,
        CancellationToken cancellationToken)
    {
        // Ожидающие письма и новые статусы не подлежат автоматическому удалению.
        if (status is not (EmailMessageStatus.Sent or EmailMessageStatus.Failed))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        // Один запрос удаляет строки без загрузки адресов и содержимого писем.
        await using NotificationsDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await dbContext.EmailMessages
            .Where(mail => mail.Status == status && mail.CompletedAtUtc < cutoff)
            .OrderBy(mail => mail.CompletedAtUtc)
            .ThenBy(mail => mail.Id)
            .Take(batchSize)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Anonymizer.Notifications.Infrastructure.Inbox;

/// <summary>
/// Записывает задание на отправку ссылки вместе с квитанцией события.
/// </summary>
/// <param name="factory">Фабрика контекста одной попытки.</param>
/// <param name="clock">Время постановки в очередь.</param>
internal sealed class EmailActionInboxHandler(IDbContextFactory<NotificationsDbContext> factory, TimeProvider clock)
{
    /// <summary>
    /// Сохраняет идентификаторы без получения адреса и секрета.
    /// </summary>
    /// <param name="requestId">Идентификатор события запроса ссылки.</param>
    /// <param name="userId">Идентификатор владельца ссылки.</param>
    /// <param name="transaction">Транзакция квитанции.</param>
    /// <param name="cancellationToken">Отмена обработки.</param>
    /// <returns>Задача записи задания.</returns>
    /// <exception cref="InvalidOperationException">Транзакция уже завершена.</exception>
    public async Task ProcessAsync(
        Guid requestId,
        Guid userId,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        // Контекст не владеет соединением обработчика входящих событий.
        NpgsqlConnection connection = transaction.Connection
            ?? throw new InvalidOperationException("Транзакция входящей очереди уже завершена.");

        await using NotificationsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Database.SetDbConnection(connection);
        await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);

        var message = EmailMessage.ScheduleAction(requestId, userId, clock.GetUtcNow());
        db.EmailMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

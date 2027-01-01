using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Anonymizer.Notifications.Infrastructure.Inbox;

/// <summary>
/// Записывает задание на отправку ссылки вместе с квитанцией события.
/// </summary>
internal sealed class EmailActionInboxHandler
{
    /// <summary>
    /// Фабрика контекста одной попытки обработчика.
    /// </summary>
    private readonly IDbContextFactory<NotificationsDbContext> _factory;

    /// <summary>
    /// Источник времени постановки задания в очередь.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="factory">Фабрика контекста одной попытки.</param>
    /// <param name="timeProvider">Время постановки в очередь.</param>
    public EmailActionInboxHandler(
        IDbContextFactory<NotificationsDbContext> factory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _factory = factory;
        _timeProvider = timeProvider;
    }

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

        await using NotificationsDbContext dbContext = await _factory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        dbContext.Database.SetDbConnection(connection);
        await dbContext.Database
            .UseTransactionAsync(
                transaction,
                cancellationToken)
            .ConfigureAwait(false);

        var message = EmailMessage.ScheduleAction(
            requestId,
            userId,
            _timeProvider.GetUtcNow());

        dbContext.EmailMessages.Add(message);

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

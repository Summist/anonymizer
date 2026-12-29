using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Events;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Infrastructure.Persistence;
using Anonymizer.Notifications.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Anonymizer.Notifications.Infrastructure.Inbox;

/// <summary>
/// Выполняет сценарий смены пароля в транзакции входящей очереди.
/// </summary>
/// <param name="factory">Фабрика контекста для отдельной попытки доставки.</param>
/// <param name="recipients">Источник подтверждённых адресов.</param>
/// <param name="renderer">Шаблон письма о смене пароля.</param>
/// <param name="timeProvider">Источник времени постановки письма в очередь.</param>
internal sealed class PasswordChangedInboxHandler(
    IDbContextFactory<NotificationsDbContext> factory,
    IUserEmailRecipientReader recipients,
    IEmailTemplateRenderer<PasswordChangedEmailModel> renderer,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Присоединяет запись письма к транзакции квитанции.
    /// </summary>
    /// <param name="change">Событие смены пароля.</param>
    /// <param name="transaction">Транзакция, открытая процессором входящей очереди.</param>
    /// <param name="cancellationToken">Отмена обработки.</param>
    /// <returns>Задача подготовки письма или подтверждённого пропуска.</returns>
    /// <exception cref="InvalidOperationException">Транзакция завершена или домен отклонил письмо.</exception>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    public async Task ProcessAsync(PasswordChanged change, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        // Соединение принадлежит процессору. Новый контекст изолирует попытки при повторе.
        NpgsqlConnection connection = transaction.Connection
            ?? throw new InvalidOperationException("Транзакция входящей очереди уже завершена.");
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Database.SetDbConnection(connection);
        await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);

        // Репозиторий и единица работы используют один контекст.
        var handler = new PasswordChangedEventHandler(recipients, renderer,
            new EmailMessageRepository(db), new NotificationsUnitOfWork(db), timeProvider);
        Result<Unit, OperationError> result = await handler.HandleAsync(change, cancellationToken).ConfigureAwait(false);

        // Обычный возврат подтверждает событие. При отказе прерываем транзакцию без данных письма в ошибке.
        switch (result)
        {
            case Unit:
                return;
            case OperationError error:
                throw new InvalidOperationException($"Не удалось поставить письмо в очередь. Код {error.Code}.");
        }
    }
}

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
internal sealed class PasswordChangedInboxHandler
{
    /// <summary>
    /// Фабрика контекста отдельной попытки доставки.
    /// </summary>
    private readonly IDbContextFactory<NotificationsDbContext> _factory;

    /// <summary>
    /// Источник подтверждённых адресов получателей.
    /// </summary>
    private readonly IUserEmailRecipientReader _recipients;

    /// <summary>
    /// Шаблон письма о смене пароля.
    /// </summary>
    private readonly IEmailTemplateRenderer<PasswordChangedEmailModel> _renderer;

    /// <summary>
    /// Источник времени постановки письма в очередь.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="factory">Фабрика контекста для отдельной попытки доставки.</param>
    /// <param name="recipients">Источник подтверждённых адресов.</param>
    /// <param name="renderer">Шаблон письма о смене пароля.</param>
    /// <param name="timeProvider">Источник времени постановки письма в очередь.</param>
    public PasswordChangedInboxHandler(
        IDbContextFactory<NotificationsDbContext> factory,
        IUserEmailRecipientReader recipients,
        IEmailTemplateRenderer<PasswordChangedEmailModel> renderer,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _factory = factory;
        _recipients = recipients;
        _renderer = renderer;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Присоединяет запись письма к транзакции квитанции.
    /// </summary>
    /// <param name="change">Событие смены пароля.</param>
    /// <param name="transaction">Транзакция, открытая процессором входящей очереди.</param>
    /// <param name="cancellationToken">Отмена обработки.</param>
    /// <returns>Задача подготовки письма или подтверждённого пропуска.</returns>
    /// <exception cref="InvalidOperationException">Транзакция завершена или домен отклонил письмо.</exception>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    public async Task ProcessAsync(
        PasswordChanged change,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        // Соединение принадлежит процессору. Новый контекст изолирует попытки при повторе.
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

        // Репозиторий и единица работы используют один контекст.
        var handler = new PasswordChangedEventHandler(
            _recipients,
            _renderer,
            new EmailMessageRepository(dbContext),
            new NotificationsUnitOfWork(dbContext),
            _timeProvider);

        Result<Unit, OperationError> result = await handler
            .HandleAsync(
                change,
                cancellationToken)
            .ConfigureAwait(false);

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

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Abstractions.Persistence;
using Anonymizer.Notifications.Domain.Emails;

using PasswordChangedEvent = Anonymizer.Identity.Contracts.Events.PasswordChanged;

namespace Anonymizer.Notifications.Application.Features.PasswordChanged;

/// <summary>
/// Ставит письмо о смене пароля в очередь при наличии подтверждённого адреса.
/// </summary>
/// <param name="recipients">Источник получателей в Identity.</param>
/// <param name="renderer">Шаблон уведомления о смене пароля.</param>
/// <param name="repository">Хранилище исходящих писем.</param>
/// <param name="unitOfWork">Сохранение изменений в транзакции получателя.</param>
/// <param name="timeProvider">Источник времени постановки в очередь.</param>
internal sealed class PasswordChangedEventHandler(
    IUserEmailRecipientReader recipients,
    IEmailTemplateRenderer<PasswordChangedEmailModel> renderer,
    IEmailMessageRepository repository,
    INotificationsUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Формирует письмо или завершает обработку без письма для недоступного получателя.
    /// </summary>
    /// <param name="change">Событие, доставленное из исходящей очереди Identity.</param>
    /// <param name="cancellationToken">Отмена обработки.</param>
    /// <returns>Успех при постановке или осознанном пропуске, иначе ошибка создания письма.</returns>
    /// <exception cref="OperationCanceledException">Обработка отменена.</exception>
    public async Task<Result<Unit, OperationError>> HandleAsync(PasswordChangedEvent change, CancellationToken cancellationToken)
    {
        // Отсутствие подтверждённого адреса окончательно для этого события.
        cancellationToken.ThrowIfCancellationRequested();
        EmailRecipient? recipient = await recipients.GetAsync(change.UserId, cancellationToken).ConfigureAwait(false);
        if (recipient is null)
        {
            return new Unit();
        }

        // В письме указываем время смены пароля, а в очереди учитываем время обработки.
        var model = new PasswordChangedEmailModel(recipient.FirstName, change.OccurredAtUtc);
        RenderedEmail email = await renderer.RenderAsync(model, cancellationToken).ConfigureAwait(false);
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            recipient.Email, email.Subject, email.TextBody, timeProvider.GetUtcNow(), email.HtmlBody);

        // Ошибку домена передаём владельцу транзакции.
        return result switch
        {
            OperationError error => error,
            EmailMessage message => await SaveAsync(message, cancellationToken).ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Сохраняет подготовленное письмо в транзакции входящей очереди.
    /// </summary>
    /// <param name="message">Письмо, прошедшее доменные проверки.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    /// <returns>Подтверждение записи письма.</returns>
    /// <exception cref="OperationCanceledException">Запись отменена.</exception>
    private async Task<Unit> SaveAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // Фиксацией после сохранения письма управляет процессор входящей очереди.
        await repository.AddAsync(message, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new Unit();
    }
}

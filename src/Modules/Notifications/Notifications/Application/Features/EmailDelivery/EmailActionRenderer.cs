using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Contracts.Users;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Application.Features.EmailConfirmation;
using Anonymizer.Notifications.Application.Features.PasswordReset;
using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Domain.Errors;

namespace Anonymizer.Notifications.Application.Features.EmailDelivery;

/// <summary>
/// Формирует письмо со ссылкой только на время одной попытки доставки.
/// </summary>
/// <param name="actions">Источник действующих ссылок.</param>
/// <param name="confirmation">Шаблон подтверждения адреса.</param>
/// <param name="reset">Шаблон сброса пароля.</param>
/// <param name="clock">Время создания письма.</param>
internal sealed class EmailActionRenderer(
    IEmailActionReader actions,
    IEmailTemplateRenderer<EmailConfirmationEmailModel> confirmation,
    IEmailTemplateRenderer<PasswordResetEmailModel> reset,
    TimeProvider clock)
{
    /// <summary>
    /// Проверяет актуальность ссылки, выбирает шаблон и валидирует письмо.
    /// </summary>
    /// <param name="userId">Владелец запроса.</param>
    /// <param name="requestId">Идентификатор события и письма.</param>
    /// <param name="cancellationToken">Отмена попытки.</param>
    /// <returns>Данные для транспорта или окончательный отказ без секрета.</returns>
    public async Task<Result<EmailDeliveryRequest, OperationError>> RenderAsync(
        Guid userId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        // Просроченное, заменённое или использованное действие не отправляем повторно.
        EmailAction? action = await actions.GetAsync(userId, requestId, cancellationToken).ConfigureAwait(false);
        if (action is null)
        {
            return new OperationError(NotificationErrorCodes.ActionUnavailable, "Ссылка больше недоступна.");
        }

        RenderedEmail email;
        if (action.IsPasswordReset)
        {
            var model = new PasswordResetEmailModel(action.FirstName, action.Token, action.ExpiresAtUtc);
            email = await reset.RenderAsync(model, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var model = new EmailConfirmationEmailModel(action.FirstName, action.Token, action.ExpiresAtUtc);
            email = await confirmation.RenderAsync(model, cancellationToken).ConfigureAwait(false);
        }

        // Применяем те же ограничения, что для писем с сохранённым содержимым.
        Result<EmailMessage, OperationError> result = EmailMessage.Create(
            action.Email, email.Subject, email.TextBody, clock.GetUtcNow(), email.HtmlBody);

        return result switch
        {
            OperationError error => error,
            EmailMessage mail => new EmailDeliveryRequest(requestId, mail.Recipient, mail.Subject, mail.TextBody, mail.HtmlBody)
        };
    }
}

using System.Net.Sockets;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Domain.Errors;

using MailKit;
using MailKit.Net.Smtp;

using MimeKit;

namespace Anonymizer.Notifications.Infrastructure.Emails.Smtp;

/// <summary>
/// Передаёт одно подготовленное письмо почтовому серверу.
/// </summary>
internal sealed class SmtpEmailSender : IEmailSender
{
    /// <summary>
    /// Проверенные настройки подключения к почтовому серверу.
    /// </summary>
    private readonly SmtpOptions _options;

    /// <summary>
    /// Создаёт экземпляр с переданными зависимостями.
    /// </summary>
    /// <param name="options">Проверенные настройки подключения.</param>
    public SmtpEmailSender(SmtpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
    }

    /// <summary>
    /// Выполняет одну ограниченную по времени попытку без изменения очереди.
    /// </summary>
    /// <param name="request">Содержимое письма для одного адресата.</param>
    /// <param name="cancellationToken">Отмена вызывающей стороны.</param>
    /// <returns>Приём письма сервером или безопасное описание отказа.</returns>
    /// <exception cref="ArgumentNullException">Не передано письмо.</exception>
    /// <exception cref="OperationCanceledException">Вызов отменён.</exception>
    public async Task<EmailSendResult> SendAsync(
        EmailDeliveryRequest request,
        CancellationToken cancellationToken)
    {
        // Один срок охватывает подключение, вход и передачу сообщения.
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        using MimeMessage message = CreateMessage(request);
        using var client = new SmtpClient();

        try
        {
            await client
                .ConnectAsync(
                    _options.Host,
                    _options.Port,
                    _options.SocketOptions,
                    limit.Token)
                .ConfigureAwait(false);

            if (_options.Username is not null)
            {
                await client
                    .AuthenticateAsync(
                        _options.Username,
                        _options.Password!,
                        limit.Token)
                    .ConfigureAwait(false);
            }

            // После положительного ответа закрытие соединения не должно запустить повтор отправки.
            await client
                .SendAsync(
                    message,
                    limit.Token)
                .ConfigureAwait(false);

            return new EmailSendResult.Sent();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && limit.IsCancellationRequested)
        {
            return TemporaryFailure();
        }
        catch (SmtpCommandException error) when ((int)error.StatusCode is >= 400 and < 500)
        {
            return TemporaryFailure();
        }
        catch (SmtpCommandException error) when ((int)error.StatusCode is >= 500 and < 600
            && error.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted)
        {
            // Ответ сервера может содержать персональные данные.
            return new EmailSendResult.PermanentFailure(
                new OperationError(
                    NotificationErrorCodes.DeliveryRejected,
                    "Почтовый сервер отклонил письмо."));
        }
        catch (Exception error) when (error is IOException or SocketException or SmtpProtocolException)
        {
            // Разрыв соединения при остановке службы не считается попыткой.
            cancellationToken.ThrowIfCancellationRequested();

            return TemporaryFailure();
        }
    }

    /// <summary>
    /// Формирует сообщение с постоянным идентификатором и альтернативными версиями содержимого.
    /// </summary>
    /// <param name="request">Проверенные данные из очереди.</param>
    /// <returns>Сообщение для почтового сервера.</returns>
    private MimeMessage CreateMessage(EmailDeliveryRequest request)
    {
        // Для повторов используем тот же идентификатор в домене отправителя.
        string domain = _options.FromAddress[(_options.FromAddress.LastIndexOf('@') + 1)..];
        var body = new BodyBuilder { TextBody = request.TextBody, HtmlBody = request.HtmlBody };
        var message = new MimeMessage
        {
            MessageId = $"{request.MessageId:N}@{domain}",
            Subject = request.Subject,
            Body = body.ToMessageBody()
        };
        message.From.Add(new MailboxAddress(
            _options.FromName,
            _options.FromAddress));
        message.To.Add(new MailboxAddress(
            string.Empty,
            request.Recipient));

        return message;
    }

    /// <summary>
    /// Формирует безопасный результат временного сбоя.
    /// </summary>
    /// <returns>Отказ с возможностью повтора.</returns>
    private static EmailSendResult.TransientFailure TemporaryFailure()
    {
        // Решение о сроке следующей попытки принимает обработчик очереди.
        return new EmailSendResult.TransientFailure(
            new OperationError(
                NotificationErrorCodes.DeliveryUnavailable,
                "Почтовый сервер временно недоступен."));
    }
}

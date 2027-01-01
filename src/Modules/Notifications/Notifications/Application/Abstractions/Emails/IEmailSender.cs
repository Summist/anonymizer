using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Notifications.Application.Abstractions.Emails;

/// <summary>
/// Выполняет одну попытку передачи письма почтовому серверу.
/// </summary>
public interface IEmailSender
{
    /// <summary>
    /// Передаёт подготовленное письмо и возвращает результат попытки.
    /// </summary>
    /// <param name="request">Данные письма для отправки одному получателю.</param>
    /// <param name="cancellationToken">Токен отмены отправки.</param>
    /// <returns>Подтверждение приёма сервером, временный или окончательный отказ.</returns>
    /// <remarks>
    /// Отправитель ограничивает время операции, не планирует повторы и не изменяет очередь.
    /// Ожидаемые отказы сервера передаются с безопасным описанием без исходного ответа,
    /// адреса и содержимого письма. Непредвиденные технические сбои передаются исключениями.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// Параметр <paramref name="request"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<EmailSendResult> SendAsync(
        EmailDeliveryRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Содержит данные для одной попытки отправки письма без доступа к состоянию очереди.
/// </summary>
/// <param name="MessageId">Идентификатор письма, общий для всех попыток отправки.</param>
/// <param name="Recipient">Адрес единственного получателя.</param>
/// <param name="Subject">Тема письма.</param>
/// <param name="TextBody">Текст письма без разметки.</param>
/// <param name="HtmlBody">Дополнительная версия с разметкой.</param>
public sealed record EmailDeliveryRequest(
    Guid MessageId,
    string Recipient,
    string Subject,
    string TextBody,
    string? HtmlBody = null)
{
    /// <summary>
    /// Возвращает описание запроса без адреса и содержимого письма.
    /// </summary>
    /// <returns>Имя типа и идентификатор письма.</returns>
    public override string ToString()
    {
        // Для сопоставления попыток достаточно идентификатора письма.
        return $"{nameof(EmailDeliveryRequest)} {{ {nameof(MessageId)} = {MessageId} }}";
    }
}

/// <summary>
/// Описывает результат одной попытки отправки письма.
/// </summary>
public readonly union EmailSendResult(
    EmailSendResult.Sent,
    EmailSendResult.TransientFailure,
    EmailSendResult.PermanentFailure)
{
    /// <summary>
    /// Почтовый сервер принял письмо без подтверждения доставки в ящик адресата.
    /// </summary>
    public sealed record Sent;

    /// <summary>
    /// Сервер временно отклонил письмо. Повтор возможен в пределах установленного лимита.
    /// </summary>
    /// <param name="Error">Безопасное описание временного отказа.</param>
    public sealed record TransientFailure(OperationError Error);

    /// <summary>
    /// Сервер окончательно отклонил письмо. Повторять отправку не следует.
    /// </summary>
    /// <param name="Error">Безопасное описание окончательного отказа.</param>
    public sealed record PermanentFailure(OperationError Error);
}

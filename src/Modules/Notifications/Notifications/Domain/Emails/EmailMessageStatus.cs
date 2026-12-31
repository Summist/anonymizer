namespace Anonymizer.Notifications.Domain.Emails;

/// <summary>
/// Состояние отправки одного письма.
/// </summary>
public enum EmailMessageStatus
{
    /// <summary>
    /// Письмо ожидает первой или повторной попытки.
    /// </summary>
    Pending = 0,

    /// <summary>
    /// Почтовый сервер принял письмо.
    /// </summary>
    Sent = 1,

    /// <summary>
    /// Отправка завершилась отказом без дальнейших попыток.
    /// </summary>
    Failed = 2,
}

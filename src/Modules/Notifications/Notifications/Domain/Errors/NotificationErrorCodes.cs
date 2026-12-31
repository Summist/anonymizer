namespace Anonymizer.Notifications.Domain.Errors;

/// <summary>
/// Стабильные коды отказов модуля уведомлений.
/// </summary>
public static class NotificationErrorCodes
{
    /// <summary>
    /// Запрос ссылки больше не действует.
    /// </summary>
    public const string ActionUnavailable = "notifications.action_unavailable";

    /// <summary>
    /// Передачу можно повторить позже.
    /// </summary>
    public const string DeliveryUnavailable = "notifications.delivery_unavailable";

    /// <summary>
    /// Сервер окончательно отклонил письмо.
    /// </summary>
    public const string DeliveryRejected = "notifications.delivery_rejected";

    /// <summary>
    /// Не указан один допустимый адрес.
    /// </summary>
    public const string InvalidRecipient = "notifications.invalid_recipient";

    /// <summary>
    /// Тема письма нарушает ограничения заголовка.
    /// </summary>
    public const string InvalidSubject = "notifications.invalid_subject";

    /// <summary>
    /// Текст письма не соответствует ограничениям.
    /// </summary>
    public const string InvalidBody = "notifications.invalid_body";

    /// <summary>
    /// Версия письма с разметкой не соответствует ограничениям.
    /// </summary>
    public const string InvalidHtmlBody = "notifications.invalid_html_body";

    /// <summary>
    /// Не задан момент создания письма.
    /// </summary>
    public const string InvalidCreationTime = "notifications.invalid_creation_time";

    /// <summary>
    /// Отправка письма уже завершена.
    /// </summary>
    public const string AlreadyCompleted = "notifications.already_completed";

    /// <summary>
    /// Попытка зарегистрирована раньше назначенного срока.
    /// </summary>
    public const string InvalidAttemptTime = "notifications.invalid_attempt_time";

    /// <summary>
    /// Повтор назначен без положительной задержки.
    /// </summary>
    public const string InvalidRetryTime = "notifications.invalid_retry_time";
}

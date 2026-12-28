namespace Anonymizer.Notifications.Infrastructure.Emails.Templates;

/// <summary>
/// Общие данные для текстовой версии и разметки письма о безопасности.
/// </summary>
internal sealed class AccountEmailContent
{
    /// <summary>
    /// Тема и заголовок письма.
    /// </summary>
    public required string Subject { get; init; }

    /// <summary>
    /// Обращение к получателю.
    /// </summary>
    public required string Greeting { get; init; }

    /// <summary>
    /// Основное сообщение.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Время события или срок действия ссылки.
    /// </summary>
    public required string TimeNote { get; init; }

    /// <summary>
    /// Рекомендация на случай, если получатель не выполнял действие.
    /// </summary>
    public required string Advice { get; init; }

    /// <summary>
    /// Адрес кнопки для писем, требующих действия.
    /// </summary>
    public string? ActionUrl { get; init; }

    /// <summary>
    /// Подпись кнопки.
    /// </summary>
    public string? ActionLabel { get; init; }

    /// <summary>
    /// Подпись автоматического уведомления.
    /// </summary>
    public const string Footer = "Это автоматическое письмо от сервиса «Анонимизатор». Отвечать на него не нужно.";

    /// <summary>
    /// Формирует обычный текст из тех же данных, что и разметка письма.
    /// </summary>
    /// <returns>Текст с полным адресом действия, если оно предусмотрено.</returns>
    public string ToPlainText()
    {
        // В текстовой версии вместо кнопки показываем ссылку отдельной строкой.
        string action = ActionUrl is null ? string.Empty : $"{ActionLabel}\n{ActionUrl}\n\n";
        return $"{Greeting}\n\n{Message}\n\n{action}{TimeNote}\n\n{Advice}\n\n{Footer}";
    }
}

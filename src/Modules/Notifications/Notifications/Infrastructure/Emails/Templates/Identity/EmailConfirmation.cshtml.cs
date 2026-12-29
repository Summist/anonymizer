using Anonymizer.Notifications.Application.Features.EmailConfirmation;
using Anonymizer.Notifications.Infrastructure.Emails.Rendering;

namespace Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity;

/// <summary>
/// Подготавливает обе версии письма «Подтверждение электронной почты».
/// </summary>
internal abstract class EmailConfirmationEmail : EmailPage<EmailConfirmationEmailModel>
{
    /// <summary>
    /// Тема письма.
    /// </summary>
    internal override string Subject => "Подтверждение электронной почты";

    /// <summary>
    /// Обращение к получателю.
    /// </summary>
    protected string Greeting => Greet(Model.FirstName);

    /// <summary>
    /// Основной текст уведомления.
    /// </summary>
    internal override string Message => "Подтвердите адрес электронной почты для вашей учётной записи в сервисе «Анонимизатор».";

    /// <summary>
    /// Подпись кнопки действия.
    /// </summary>
    protected const string ActionLabel = "Подтвердить адрес";

    /// <summary>
    /// Ссылка с однократно закодированным параметром.
    /// </summary>
    protected string ActionUrl => CreateLink(Model.Token);

    /// <summary>
    /// Срок действия ссылки в UTC.
    /// </summary>
    protected string TimeNote => $"Ссылка действует до {FormatTime(Model.ExpiresAtUtc)}.";

    /// <summary>
    /// Рекомендация получателю.
    /// </summary>
    protected const string Advice = "Если вы не запрашивали подтверждение, проигнорируйте это письмо.";

    /// <summary>
    /// Текстовая версия с полным адресом действия.
    /// </summary>
    internal override string TextBody =>
        $"{Greeting}\n\n{Message}\n\n{ActionLabel}\n{ActionUrl}\n\n{TimeNote}\n\n{Advice}";
}

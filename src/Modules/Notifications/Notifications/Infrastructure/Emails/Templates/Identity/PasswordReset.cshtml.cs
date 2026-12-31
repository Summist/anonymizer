using Anonymizer.Notifications.Application.Features.PasswordReset;
using Anonymizer.Notifications.Infrastructure.Emails.Rendering;

namespace Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity;

/// <summary>
/// Подготавливает обе версии письма «Сброс пароля».
/// </summary>
internal abstract class PasswordResetEmail : EmailPage<PasswordResetEmailModel>
{
    /// <summary>
    /// Тема письма.
    /// </summary>
    internal override string Subject => "Сброс пароля";

    /// <summary>
    /// Обращение к получателю.
    /// </summary>
    protected string Greeting => Greet(Model.FirstName);

    /// <summary>
    /// Основной текст уведомления.
    /// </summary>
    internal override string Message => "Мы получили запрос на сброс пароля в сервисе «Анонимизатор». Чтобы задать новый пароль, перейдите по одноразовой ссылке.";

    /// <summary>
    /// Подпись кнопки действия.
    /// </summary>
    protected const string ActionLabel = "Задать новый пароль";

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
    protected const string Advice = "Если вы не запрашивали сброс, проигнорируйте письмо. Ваш пароль останется прежним.";

    /// <summary>
    /// Текстовая версия с полным адресом действия.
    /// </summary>
    internal override string TextBody =>
        $"{Greeting}\n\n{Message}\n\n{ActionLabel}\n{ActionUrl}\n\n{TimeNote}\n\n{Advice}";
}

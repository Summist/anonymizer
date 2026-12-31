using Anonymizer.Notifications.Application.Features.PasswordChanged;
using Anonymizer.Notifications.Infrastructure.Emails.Rendering;

namespace Anonymizer.Notifications.Infrastructure.Emails.Templates.Identity;

/// <summary>
/// Подготавливает обе версии письма «Пароль изменён».
/// </summary>
internal abstract class PasswordChangedEmail : EmailPage<PasswordChangedEmailModel>
{
    /// <summary>
    /// Тема письма.
    /// </summary>
    internal override string Subject => "Пароль изменён";

    /// <summary>
    /// Обращение к получателю.
    /// </summary>
    protected string Greeting => Greet(Model.FirstName);

    /// <summary>
    /// Основной текст уведомления.
    /// </summary>
    internal override string Message => "Пароль вашей учётной записи в сервисе «Анонимизатор» изменён. Чтобы продолжить работу, войдите с новым паролем.";

    /// <summary>
    /// Время смены пароля в UTC.
    /// </summary>
    protected string TimeNote => $"Время изменения — {FormatTime(Model.ChangedAtUtc)}.";

    /// <summary>
    /// Рекомендация получателю.
    /// </summary>
    protected const string Advice = "Если вы не меняли пароль, сразу свяжитесь с администратором.";

    /// <summary>
    /// Текстовая версия без ссылок.
    /// </summary>
    internal override string TextBody =>
        $"{Greeting}\n\n{Message}\n\n{TimeNote}\n\n{Advice}";
}

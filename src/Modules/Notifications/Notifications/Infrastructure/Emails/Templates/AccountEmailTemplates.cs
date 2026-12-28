using System.Globalization;

using Anonymizer.Notifications.Application.Emails.Templates;

namespace Anonymizer.Notifications.Infrastructure.Emails.Templates;

/// <summary>
/// Определяет содержание трёх писем о безопасности учётной записи.
/// </summary>
internal static class AccountEmailTemplates
{
    /// <summary>
    /// Ограничение длины имени в приветствии.
    /// </summary>
    private const int MaxFirstNameLength = 100;

    /// <summary>
    /// Ограничение длины исходного значения до кодирования в ссылке.
    /// </summary>
    private const int MaxTokenLength = 2048;

    /// <summary>
    /// Формирует уведомление о состоявшейся смене пароля.
    /// </summary>
    /// <param name="model">Имя и время события.</param>
    /// <returns>Данные письма без кнопки действия.</returns>
    /// <exception cref="ArgumentException">Некорректное имя или время.</exception>
    internal static AccountEmailContent PasswordChanged(PasswordChangedEmailModel model)
    {
        // Время относится к смене пароля, даже если письмо доставляется позже.
        return new AccountEmailContent
        {
            Subject = "Пароль изменён",
            Greeting = Greet(model.FirstName),
            Message = "Пароль вашей учётной записи в сервисе «Анонимизатор» изменён. Чтобы продолжить работу, войдите с новым паролем.",
            TimeNote = $"Время изменения — {FormatTime(model.ChangedAtUtc)}.",
            Advice = "Если вы не меняли пароль, сразу свяжитесь с администратором."
        };
    }

    /// <summary>
    /// Формирует приглашение подтвердить адрес электронной почты.
    /// </summary>
    /// <param name="model">Имя, одноразовое значение и срок действия.</param>
    /// <param name="endpoint">Доверенный адрес подтверждения.</param>
    /// <returns>Данные письма со ссылкой подтверждения.</returns>
    /// <exception cref="ArgumentException">Данные шаблона недопустимы.</exception>
    internal static AccountEmailContent ConfirmEmail(EmailConfirmationEmailModel model, Uri endpoint)
    {
        // Адрес назначения выбирается при регистрации шаблона.
        return new AccountEmailContent
        {
            Subject = "Подтверждение электронной почты",
            Greeting = Greet(model.FirstName),
            Message = "Подтвердите адрес электронной почты для вашей учётной записи в сервисе «Анонимизатор».",
            ActionLabel = "Подтвердить адрес",
            ActionUrl = CreateLink(endpoint, model.Token),
            TimeNote = $"Ссылка действует до {FormatTime(model.ExpiresAtUtc)}.",
            Advice = "Если вы не запрашивали подтверждение, проигнорируйте это письмо."
        };
    }

    /// <summary>
    /// Формирует письмо для сброса пароля по одноразовой ссылке.
    /// </summary>
    /// <param name="model">Имя, одноразовое значение и срок действия.</param>
    /// <param name="endpoint">Доверенный адрес сброса пароля.</param>
    /// <returns>Данные письма со ссылкой сброса.</returns>
    /// <exception cref="ArgumentException">Данные шаблона недопустимы.</exception>
    internal static AccountEmailContent ResetPassword(PasswordResetEmailModel model, Uri endpoint)
    {
        // Получение письма само по себе не изменяет пароль.
        return new AccountEmailContent
        {
            Subject = "Сброс пароля",
            Greeting = Greet(model.FirstName),
            Message = "Мы получили запрос на сброс пароля в сервисе «Анонимизатор». Чтобы задать новый пароль, перейдите по одноразовой ссылке.",
            ActionLabel = "Задать новый пароль",
            ActionUrl = CreateLink(endpoint, model.Token),
            TimeNote = $"Ссылка действует до {FormatTime(model.ExpiresAtUtc)}.",
            Advice = "Если вы не запрашивали сброс, проигнорируйте письмо. Ваш пароль останется прежним."
        };
    }

    /// <summary>
    /// Подготавливает однострочное приветствие для обеих версий.
    /// </summary>
    /// <param name="firstName">Имя получателя.</param>
    /// <returns>Приветствие без предварительного кодирования.</returns>
    /// <exception cref="ArgumentException">Имя пустое, слишком длинное или содержит управляющие символы.</exception>
    private static string Greet(string firstName)
    {
        // Экранирование выполняет только макет, иначе в текст попадут сущности разметки.
        if (firstName is null || firstName.Length > MaxFirstNameLength
            || string.IsNullOrWhiteSpace(firstName) || firstName.Any(char.IsControl))
        {
            throw new ArgumentException("Недопустимое имя для приветствия.", nameof(firstName));
        }

        return $"Здравствуйте, {firstName}!";
    }

    /// <summary>
    /// Получает время с явным обозначением часового пояса.
    /// </summary>
    /// <param name="time">Момент события или окончания действия ссылки.</param>
    /// <returns>Дата и время по всемирному времени.</returns>
    /// <exception cref="ArgumentException">Момент не задан.</exception>
    private static string FormatTime(DateTimeOffset time)
    {
        // Результат не зависит от настроек машины, на которой работает обработчик.
        if (time == default)
        {
            throw new ArgumentException("Не задано время для письма.", nameof(time));
        }

        return time.UtcDateTime.ToString("dd.MM.yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Добавляет одноразовое значение к заранее проверенному адресу.
    /// </summary>
    /// <param name="endpoint">Адрес из настроек приложения.</param>
    /// <param name="token">Исходное значение для параметра ссылки.</param>
    /// <returns>Абсолютная ссылка на заданную операцию.</returns>
    /// <exception cref="ArgumentException">Значение отсутствует или нарушает ограничения.</exception>
    private static string CreateLink(Uri endpoint, string token)
    {
        // Кодируем только значение параметра, сохраняя адрес и путь из конфигурации.
        if (token is null || token.Length > MaxTokenLength
            || string.IsNullOrWhiteSpace(token) || token.Any(char.IsControl))
        {
            throw new ArgumentException("Недопустимое одноразовое значение.", nameof(token));
        }

        return $"{endpoint.AbsoluteUri}?token={Uri.EscapeDataString(token)}";
    }
}

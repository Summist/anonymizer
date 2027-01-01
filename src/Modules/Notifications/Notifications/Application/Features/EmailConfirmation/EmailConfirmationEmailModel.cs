namespace Anonymizer.Notifications.Application.Features.EmailConfirmation;

/// <summary>
/// Данные для подтверждения электронной почты.
/// </summary>
/// <param name="FirstName">Имя для приветствия.</param>
/// <param name="Token">Одноразовое значение для ссылки без предварительного кодирования.</param>
/// <param name="ExpiresAtUtc">Срок действия ссылки.</param>
public sealed record EmailConfirmationEmailModel(
    string FirstName,
    string Token,
    DateTimeOffset ExpiresAtUtc)
{
    /// <summary>
    /// Возвращает название модели без данных получателя.
    /// </summary>
    /// <returns>Имя типа модели.</returns>
    public override string ToString()
    {
        // Скрываем данные письма при случайном выводе модели.
        return nameof(EmailConfirmationEmailModel);
    }
}

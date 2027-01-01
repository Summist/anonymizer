namespace Anonymizer.Notifications.Application.Features.PasswordChanged;

/// <summary>
/// Данные для уведомления о смене пароля.
/// </summary>
/// <param name="FirstName">Имя для приветствия.</param>
/// <param name="ChangedAtUtc">Момент смены пароля.</param>
public sealed record PasswordChangedEmailModel(
    string FirstName,
    DateTimeOffset ChangedAtUtc)
{
    /// <summary>
    /// Возвращает название модели без данных получателя.
    /// </summary>
    /// <returns>Имя типа модели.</returns>
    public override string ToString()
    {
        // Скрываем данные письма при случайном выводе модели.
        return nameof(PasswordChangedEmailModel);
    }
}
